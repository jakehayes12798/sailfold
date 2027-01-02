using System.Text.Json;
using System.Text.Json.Serialization;
using Npgsql;
using Sailfold.Core.Auditing;
using Sailfold.Core.Configuration;
using Sailfold.Data;
using Sailfold.Lens.Finance.Models;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Lens.Finance.Services;

/// <summary>One linked bank as written to a carry-over file. It names the access token's secret and never holds the token.</summary>
/// <param name="ItemId">Plaid's id for the connection.</param>
/// <param name="AccessTokenSecretId">The Secrets Manager id of the access token.</param>
/// <param name="Institution">The bank or brokerage's name.</param>
/// <param name="Person">The name of the person who owns the connection. Edit it to choose who owns it in the new database.</param>
/// <param name="Status">The connection's status.</param>
/// <param name="Investments">Whether the connection is an investments connection.</param>
/// <param name="ConnectedAt">When the connection was made.</param>
public sealed record CarriedBankLink(
    [property: JsonRequired] string ItemId,
    [property: JsonRequired] string AccessTokenSecretId,
    [property: JsonRequired] string Institution,
    [property: JsonRequired] string Person,
    [property: JsonRequired] string Status,
    [property: JsonRequired] bool Investments,
    [property: JsonRequired] DateTimeOffset ConnectedAt
);

/// <summary>What an import did.</summary>
/// <param name="Added">Banks written to the database.</param>
/// <param name="AlreadyThere">Banks the database already held.</param>
/// <param name="Disconnected">Banks left out because they were disconnected.</param>
public sealed record BankLinkImport(int Added, int AlreadyThere, int Disconnected);

/// <summary>
/// Carries linked banks into an empty database without relinking (Issue #339). Plaid's access tokens stay in Secrets
/// Manager; only the records that point to them move.
/// </summary>
public static class BankLinkTransfer
{
    // A missing "investments" would default to false, and an investments connection must never reach /transactions/sync
    // (it adds the Transactions product). So every field is required, and a misspelled one is refused by name.
    private static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    /// <summary>Reads every linked bank. It uses plain SQL, so it also reads a database an earlier release migrated, and changes nothing.</summary>
    /// <param name="connectionString">The database to read.</param>
    /// <param name="ct">Cancels the read.</param>
    /// <returns>The linked banks, oldest first.</returns>
    /// <exception cref="InvalidOperationException">The database's tables predate the names this export reads.</exception>
    public static async Task<IReadOnlyList<CarriedBankLink>> ReadAsync(
        string connectionString,
        CancellationToken ct = default
    )
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand(
            """
            SELECT i.item_id, i.access_token_secret_id, i.institution_name, s.display_name, i.status, i.investments, i.connected_at
            FROM finance.plaid_item AS i
            INNER JOIN core.data_subject AS s ON s.id = i.subject_id
            ORDER BY i.connected_at, i.item_id
            """,
            connection
        );
        await using var reader = await ExecuteAsync(command, ct);
        var links = new List<CarriedBankLink>();
        while (await reader.ReadAsync(ct))
            links.Add(
                new CarriedBankLink(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetBoolean(5),
                    reader.GetFieldValue<DateTimeOffset>(6)
                )
            );
        return links;
    }

    private static async Task<NpgsqlDataReader> ExecuteAsync(NpgsqlCommand command, CancellationToken ct)
    {
        try
        {
            return await command.ExecuteReaderAsync(ct);
        }
        catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.UndefinedTable or PostgresErrorCodes.UndefinedColumn)
        {
            throw new InvalidOperationException(
                $"The linked banks could not be read: {ex.MessageText}. This database has no linked-bank tables under the names this release reads, "
                    + "so it was made by a release older than the current naming standard (Issue #188), or it is not a Sailfold database. "
                    + "Next step: check which database is configured. If it is that old install, disconnect its banks and link them again (docs/rename-to-sailfold.md).",
                ex
            );
        }
    }

    /// <summary>Writes the links as the text of a carry-over file.</summary>
    /// <param name="links">The linked banks.</param>
    /// <returns>The file's text.</returns>
    public static string Serialize(IReadOnlyList<CarriedBankLink> links) => JsonSerializer.Serialize(links, Format);

    /// <summary>Reads the text of a carry-over file.</summary>
    /// <param name="text">The file's text.</param>
    /// <returns>The linked banks.</returns>
    /// <exception cref="InvalidOperationException">The text is not a carry-over file, or an entry lacks a field or has an unknown one.</exception>
    public static IReadOnlyList<CarriedBankLink> Parse(string text)
    {
        try
        {
            return JsonSerializer.Deserialize<List<CarriedBankLink>>(text, Format) is { } links && links.All(l => l is not null)
                ? links
                : throw new JsonException("The file holds no list of banks.");
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException(
                $"The carry-over file could not be read, so nothing was imported: {ex.Message} Next step: export it again, or undo your edit."
            );
        }
    }

    /// <summary>
    /// Writes the links into the database. Every link is checked first; if any is refused, nothing is written. A bank the
    /// database already holds is left as it is, and a disconnected one is left out. The sync position is left empty, so the
    /// first sync reads the history again.
    /// </summary>
    /// <param name="links">The linked banks.</param>
    /// <param name="core">The new database's people.</param>
    /// <param name="finance">The new database's finance records.</param>
    /// <param name="tokens">The store that holds Plaid access tokens.</param>
    /// <param name="ct">Cancels the import.</param>
    /// <returns>What was done.</returns>
    /// <exception cref="InvalidOperationException">A link was refused; the message lists each cause.</exception>
    public static async Task<BankLinkImport> ImportAsync(
        IReadOnlyList<CarriedBankLink> links,
        IDbContextFactory<CoreDbContext> core,
        IDbContextFactory<FinanceDbContext> finance,
        ISecretStore tokens,
        CancellationToken ct = default
    )
    {
        await using var people = await core.CreateDbContextAsync(ct);
        await using var db = await finance.CreateDbContextAsync(ct);
        var subjects = await people.DataSubjects.AsNoTracking().Where(s => s.Kind == DataSubjectKind.Person).ToListAsync(ct);
        var existing = await db.PlaidItems.AsNoTracking().ToListAsync(ct);

        var problems = new List<string>();
        var toAdd = new List<PlaidItem>();
        var seenItems = new HashSet<string>(StringComparer.Ordinal);
        var seenSecrets = new HashSet<string>(StringComparer.Ordinal);
        int alreadyThere = 0,
            disconnected = 0;

        for (var i = 0; i < links.Count; i++)
        {
            var link = links[i];
            var label = $"Bank {i + 1} ({link.Institution})";
            if (link.Status == PlaidItem.Disconnected)
            {
                disconnected++;
                continue;
            }
            if (link.Status is not (PlaidItem.Active or PlaidItem.NeedsReconnect or PlaidItem.DisconnectPending))
            {
                problems.Add($"{label}: the status '{link.Status}' is not one this release knows. Restore the exported value.");
                continue;
            }
            if (
                string.IsNullOrWhiteSpace(link.ItemId)
                || string.IsNullOrWhiteSpace(link.AccessTokenSecretId)
                || string.IsNullOrWhiteSpace(link.Institution)
            )
            {
                problems.Add($"{label}: the item id, secret id or institution name is empty. Export the file again.");
                continue;
            }
            if (link.ItemId.Length > 100 || link.AccessTokenSecretId.Length > 100 || link.Institution.Length > 200)
            {
                problems.Add($"{label}: the item id, secret id or institution name is too long. Export the file again.");
                continue;
            }
            if (!seenItems.Add(link.ItemId) || !seenSecrets.Add(link.AccessTokenSecretId))
            {
                problems.Add($"{label}: its item id or secret id appears twice in the file. Remove the duplicate entry.");
                continue;
            }
            // The database keeps person names unique whatever their case (ux_data_subject_kind_name), so at most one matches.
            var owner = subjects.FirstOrDefault(s => string.Equals(s.DisplayName, link.Person, StringComparison.OrdinalIgnoreCase));
            if (owner is null)
            {
                problems.Add(
                    $"{label}: no person in the new database is named '{link.Person}'. "
                        + "Add that person, or change \"person\" in the file to the name of one who is there."
                );
                continue;
            }
            var held = existing.FirstOrDefault(e => e.ItemId == link.ItemId || e.AccessTokenSecretId == link.AccessTokenSecretId);
            if (held is not null)
            {
                if (held.ItemId == link.ItemId && held.AccessTokenSecretId == link.AccessTokenSecretId && held.SubjectId == owner.Id)
                    alreadyThere++;
                else
                    problems.Add(
                        $"{label}: the database already holds its item id or secret id under a different owner or connection. Remove the entry from the file."
                    );
                continue;
            }
            string? token = null;
            string cause = "the secret is empty";
            try
            {
                token = await tokens.ReadAsync(link.AccessTokenSecretId, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                cause = ex.Message;
            }
            if (string.IsNullOrWhiteSpace(token))
            {
                problems.Add(
                    $"{label}: its access token could not be read from Secrets Manager ({cause}). Check that bws is installed, the access token can read the Plaid secrets, and the secret was not deleted."
                );
                continue;
            }
            toAdd.Add(
                new PlaidItem
                {
                    SubjectId = owner.Id,
                    ItemId = link.ItemId,
                    AccessTokenSecretId = link.AccessTokenSecretId,
                    InstitutionName = link.Institution,
                    Status = link.Status,
                    Investments = link.Investments,
                    ConnectedAt = link.ConnectedAt.ToUniversalTime(),
                }
            );
        }

        if (problems.Count > 0)
            throw new InvalidOperationException(
                $"Nothing was imported. Fix these and run the import again:{Environment.NewLine}{string.Join(Environment.NewLine, problems)}"
            );

        var audit = AuditContext.Current;
        foreach (var item in toAdd)
        {
            db.PlaidItems.Add(item);
            db.ChangeLog.Add(
                new FinanceChangeLogEntry
                {
                    Action = "import",
                    Kind = "plaid_item",
                    RecordId = item.Id,
                    SubjectId = item.SubjectId,
                    After = JsonSerializer.Serialize(new { status = item.Status, investments = item.Investments }),
                    Actor = audit.Actor,
                    Origin = audit.Origin,
                    RequestId = audit.RequestId,
                }
            );
        }
        // One save is one transaction, so a failure here leaves nothing half-written.
        await db.SaveChangesAsync(ct);
        return new BankLinkImport(toAdd.Count, alreadyThere, disconnected);
    }
}
