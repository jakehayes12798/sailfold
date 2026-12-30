using Microsoft.EntityFrameworkCore;
using Sailfold.Data;
using Sailfold.Lens.Bills.Models;
using Npgsql;
using NpgsqlTypes;

namespace Sailfold.Lens.Bills.Services;

/// <summary>Stores successful local Bills Lens observations in PostgreSQL.</summary>
public sealed class BillHistory(NpgsqlDataSource database)
{
    /// <summary>Applies the <c>bills</c> migrations, then removes demonstration bills, using the local database owner connection.</summary>
    /// <param name="cancellationToken">Cancels the migration.</param>
    /// <returns>A task that completes when the schema is up to date.</returns>
    public async Task MigrateAsync(CancellationToken cancellationToken = default)
    {
        var options = new DbContextOptionsBuilder<BillsDbContext>();
        BillsDbContext.Configure(options, database);
        await using var context = new BillsDbContext(options.Options);
        await context.Database.MigrateSailfoldAsync(cancellationToken);
        await RemoveExampleBillsAsync(cancellationToken);
    }

    /// <summary>Removes the made-up bills that an earlier release's demonstration source stored beside real ones.</summary>
    private async Task RemoveExampleBillsAsync(CancellationToken cancellationToken)
    {
        await using var command = database.CreateCommand(
            "DELETE FROM bills.observations WHERE source = 'ExampleBillSource'"
        );
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Saves a successful observation or returns the last stored bill alongside a failed refresh status.</summary>
    public async Task<BillReport> ApplyAsync(
        string source,
        BillReport report,
        CancellationToken cancellationToken = default
    )
    {
        if (report.Success)
        {
            const string sql = """
                INSERT INTO bills.observations
                    (source, name, amount, due_date, payment_url, created_at, updated_at)
                VALUES (@source, @name, @amount, @due, @url, @at, @at)
                ON CONFLICT (source, amount, due_date) DO UPDATE
                SET name = EXCLUDED.name, payment_url = EXCLUDED.payment_url,
                    updated_at = EXCLUDED.updated_at
                WHERE bills.observations.updated_at <= EXCLUDED.updated_at
                """;
            await using var command = database.CreateCommand(sql);
            command.Parameters.AddWithValue("source", source);
            command.Parameters.AddWithValue("name", report.Name);
            command.Parameters.AddWithValue("amount", report.AmountDue);
            command.Parameters.Add("due", NpgsqlDbType.Date).Value = report.DueDate is { } due
                ? DateOnly.FromDateTime(due)
                : DBNull.Value;
            command.Parameters.AddWithValue("url", report.PaymentUrl);
            command.Parameters.AddWithValue("at", report.FetchedAt.ToUniversalTime());
            await command.ExecuteNonQueryAsync(cancellationToken);
            return report;
        }

        var last = (await ReadAsync(1, source, cancellationToken)).FirstOrDefault();
        if (last is null)
            return report;

        last.Success = false;
        last.IsCached = true;
        last.Message = report.Message;
        return last;
    }

    /// <summary>Lists recent distinct observations, newest refresh first, without contacting providers.</summary>
    public async Task<IReadOnlyList<BillReport>> ReadAsync(
        int limit,
        string? source = null,
        CancellationToken cancellationToken = default
    )
    {
        if (limit is < 1 or > 250)
            throw new ArgumentOutOfRangeException(
                nameof(limit),
                limit,
                "The bill history limit must be between 1 and 250. Choose a limit in that range."
            );

        const string sql = """
            SELECT name, amount, due_date, payment_url, updated_at
            FROM bills.observations
            """;
        await using var command = database.CreateCommand(
            sql
                + (source is null ? "" : "\nWHERE source = @source")
                + "\nORDER BY updated_at DESC, id DESC LIMIT @limit"
        );
        if (source is not null)
            command.Parameters.AddWithValue("source", source);
        command.Parameters.AddWithValue("limit", limit);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var results = new List<BillReport>();
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(
                new BillReport
                {
                    Name = reader.GetString(0),
                    AmountDue = reader.GetDecimal(1),
                    DueDate = reader.IsDBNull(2)
                        ? null
                        : reader.GetFieldValue<DateOnly>(2).ToDateTime(TimeOnly.MinValue),
                    PaymentUrl = reader.GetString(3),
                    FetchedAt = reader.GetDateTime(4),
                    Success = true,
                    IsCached = true,
                    Message = "Stored bill observation.",
                }
            );
        }
        return results;
    }
}
