using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using Sailfold.Core.Auditing;
using Sailfold.Core.Configuration;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Microsoft.EntityFrameworkCore;
using Serilog;

namespace Sailfold.Lens.Mail;

/// <summary>A connected mailbox as a caller sees it.</summary>
/// <param name="Id">The mailbox id.</param>
/// <param name="Account">The name it was given.</param>
/// <param name="Shared">Whether every adult may read it.</param>
/// <param name="Yours">Whether the caller connected it.</param>
public sealed record MailboxSummary(Guid Id, string Account, bool Shared, bool Yours);

/// <summary>A connection the server started and is waiting on. Holds the PKCE verifier, so it never leaves the server.</summary>
/// <param name="State">The one-use state.</param>
/// <param name="Verifier">The PKCE verifier.</param>
/// <param name="Login">The login that asked.</param>
/// <param name="PersonId">The person who asked.</param>
/// <param name="PersonName">Their display name, shown before Google's consent page.</param>
/// <param name="Alias">The mailbox name.</param>
/// <param name="Shared">Whether the mailbox is shared.</param>
/// <param name="ExpiresAt">When the link stops working.</param>
public sealed record PendingMailbox(
    string State,
    string Verifier,
    string Login,
    Guid PersonId,
    string PersonName,
    string Alias,
    bool Shared,
    DateTimeOffset ExpiresAt
);

/// <summary>What the confirmation page needs to show before sending someone to Google.</summary>
/// <param name="PersonName">Who will be able to read the mailbox.</param>
/// <param name="Alias">The mailbox name.</param>
/// <param name="Shared">Whether every adult will be able to read it.</param>
/// <param name="GoogleUrl">Google's consent address.</param>
/// <param name="PersonId">The person who asked, the only one whose browser may finish the link.</param>
public sealed record MailboxConsent(
    string PersonName,
    string Alias,
    bool Shared,
    string GoogleUrl,
    Guid PersonId = default
);

/// <summary>
/// Connected Google mailboxes and who may use them. A personal mailbox is its owner's alone: guardians and health-style shares do
/// not reach it. A shared mailbox belongs to every adult equally; a child never sees it. Uses of another person's (shared) mailbox,
/// refusals, connections and disconnections go to the access log, without any address, search text or message content.
/// </summary>
/// <param name="options">The Google settings.</param>
/// <param name="coreFactory">The household-scoped database.</param>
/// <param name="secrets">Where client credentials and refresh tokens live.</param>
/// <param name="oauth">Google's sign-in calls.</param>
/// <param name="gmail">Google's Gmail MCP server.</param>
/// <param name="clock">The clock.</param>
public sealed partial class MailboxService(
    GoogleMailOptions options,
    IDbContextFactory<CoreDbContext> coreFactory,
    ISecretStore secrets,
    GoogleOAuth oauth,
    IGmailMcp gmail,
    TimeProvider clock
)
{
    /// <summary>The access log domain.</summary>
    public const string Domain = "mail";

    /// <summary>How long a connection link works.</summary>
    public static readonly TimeSpan LinkLifetime = TimeSpan.FromMinutes(10);

    private const int MaxPending = 50;
    private const string NotFound =
        "No connected mailbox with that name is available to you. Next step: call list_mailboxes, or connect one with start_mailbox_connection.";

    private readonly ConcurrentDictionary<string, PendingMailbox> _pending = new();

    /// <summary>Lists the mailboxes the caller may use.</summary>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The mailboxes, the caller's own first.</returns>
    public async Task<IReadOnlyList<MailboxSummary>> ListAsync(CancellationToken ct = default)
    {
        await using var core = await coreFactory.CreateDbContextAsync(ct);
        var (me, adult, _) = await CallerAsync(core);
        return
        [
            .. (await VisibleAsync(core, me, adult, ct))
                .OrderByDescending(m => m.OwnerPersonId == me)
                .ThenBy(m => m.Alias, StringComparer.Ordinal)
                .Select(m => new MailboxSummary(m.Id, m.Alias, m.IsShared, m.OwnerPersonId == me)),
        ];
    }

    /// <summary>Starts connecting a mailbox and returns the address of Sailfold's own confirmation page.</summary>
    /// <param name="alias">The name to give the mailbox.</param>
    /// <param name="shared">Whether every adult may read it.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The link and when it expires.</returns>
    /// <exception cref="ToolException">Not set up, a bad name, or the caller may not share.</exception>
    public async Task<(string Url, DateTimeOffset ExpiresAt)> StartAsync(
        string? alias,
        bool shared,
        CancellationToken ct = default
    )
    {
        RequireConfigured();
        var name = alias?.Trim().ToLowerInvariant() ?? "";
        if (!AliasPattern().IsMatch(name))
            throw new ToolException(
                "A mailbox needs a short name of 1 to 40 lower-case letters, digits or hyphens, such as 'personal' or 'family'. Do not use the email address. Retry with such a name."
            );
        await using var core = await coreFactory.CreateDbContextAsync(ct);
        var (me, adult, caller) = await CallerAsync(core);
        if (shared && !adult)
            throw new UnauthorizedAccessException("Only an adult can connect a shared mailbox.");
        var clash = (await VisibleAsync(core, me, adult, ct)).FirstOrDefault(m =>
            m.Alias == name && m.IsShared != shared
        );
        if (clash is not null)
            throw new ToolException(
                $"A {(clash.IsShared ? "shared" : "personal")} mailbox already uses the name '{name}'. Choose another name, or disconnect that one first."
            );

        var now = clock.GetUtcNow();
        foreach (var (state, p) in _pending)
            if (p.ExpiresAt <= now || (p.PersonId == me && p.Alias == name))
                _pending.TryRemove(state, out _);
        if (_pending.Count >= MaxPending)
            throw new ToolException(
                "Too many mailbox sign-ins are waiting. Try again in a few minutes."
            );
        var pending = new PendingMailbox(
            GoogleOAuth.NewSecret(),
            GoogleOAuth.NewSecret(),
            caller.Login,
            me,
            caller.Name ?? "a household member",
            name,
            shared,
            now + LinkLifetime
        );
        _pending[pending.State] = pending;
        await LogAsync(core, caller, me, "start_mailbox_connection", "allowed", 0);
        var origin = new Uri(options.RedirectUri!).GetLeftPart(UriPartial.Authority);
        return ($"{origin}/google/connect?state={pending.State}", pending.ExpiresAt);
    }

    /// <summary>What to show before Google's consent page, or null when the link is unknown, used or expired.</summary>
    /// <param name="state">The state from the link.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The details, or null.</returns>
    public async Task<MailboxConsent?> ConsentAsync(string? state, CancellationToken ct = default)
    {
        if (
            state is null
            || !_pending.TryGetValue(state, out var p)
            || p.ExpiresAt <= clock.GetUtcNow()
        )
            return null;
        var clientId = await secrets.ReadAsync(options.ClientIdSecretId!, ct);
        return new MailboxConsent(
            p.PersonName,
            p.Alias,
            p.Shared,
            GoogleOAuth.AuthorizeUrl(clientId, options.RedirectUri!, p.State, p.Verifier),
            p.PersonId
        );
    }

    /// <summary>Finishes a connection Google returned. Never throws; the message is safe to show in a browser.</summary>
    /// <param name="state">The returned state.</param>
    /// <param name="code">The authorization code.</param>
    /// <param name="error">Google's error, if the person declined.</param>
    /// <param name="browserPersonId">The person the returning browser is signed in as; nothing is stored unless they asked for the link.</param>
    /// <returns>Whether it connected, and what to tell the person.</returns>
    public async Task<(bool Connected, string Message)> CompleteAsync(
        string? state,
        string? code,
        string? error,
        Guid? browserPersonId
    )
    {
        if (
            state is null
            || !_pending.TryRemove(state, out var p)
            || p.ExpiresAt <= clock.GetUtcNow()
        )
            return (
                false,
                "This link has expired or was already used. Ask your assistant for a new one."
            );
        if (browserPersonId != p.PersonId)
            return (
                false,
                "Nothing was connected, because this browser is not signed in as the person who asked for the link. Ask your assistant for a new link, then open it in a browser signed in to your own Sailfold web app."
            );
        if (error is not null || string.IsNullOrEmpty(code))
            return (
                false,
                "Google sign-in was not completed, so nothing was connected. Ask your assistant to start again."
            );

        using var scope = AuditContext.Begin(p.Login, "remote", Guid.NewGuid().ToString("N"));
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var ct = limit.Token;
        try
        {
            await using var core = await coreFactory.CreateDbContextAsync(ct);
            // Checked again: the person may have lost adult access since the link was made.
            if (p.Shared && !await HouseholdAccess.IsAdultAsync(core, p.PersonId, ct))
                return (false, "You can no longer connect a shared mailbox.");
            var clientId = await secrets.ReadAsync(options.ClientIdSecretId!, ct);
            var clientSecret = await secrets.ReadAsync(options.ClientSecretId!, ct);
            var refresh = await oauth.ExchangeCodeAsync(
                clientId,
                clientSecret,
                code,
                options.RedirectUri!,
                p.Verifier,
                ct
            );
            await SaveAsync(core, p, refresh, ct);
            return (true, "The mailbox is connected, read-only. You can close this tab.");
        }
        catch (ToolException ex)
        {
            Log.Warning("Mailbox connection failed: {Reason}", ex.Message);
            return (false, ex.Message);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Mailbox connection failed unexpectedly");
            return (
                false,
                "The mailbox was not connected. The household administrator can find the reason in the gateway log. Then ask your assistant to start again."
            );
        }
    }

    /// <summary>Searches one mailbox with Gmail search syntax.</summary>
    /// <param name="account">The mailbox name or id.</param>
    /// <param name="query">The Gmail search.</param>
    /// <param name="maxResults">Threads to return, 1 to 50.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>Google's result.</returns>
    public Task<JsonElement> SearchAsync(
        string? account,
        string? query,
        int maxResults,
        CancellationToken ct = default
    )
    {
        if (string.IsNullOrWhiteSpace(query))
            throw new ToolException(
                "No search text was given. Retry with Gmail search syntax, such as 'from:example.com newer_than:30d'."
            );
        if (maxResults is < 1 or > 50)
            throw new ToolException(
                $"maxResults must be between 1 and 50, not {maxResults}. Retry with a value in that range."
            );
        return ReadAsync(
            account,
            "search_email",
            "search_threads",
            new Dictionary<string, object?> { ["query"] = query, ["pageSize"] = maxResults },
            ct
        );
    }

    /// <summary>Reads one message as plain text.</summary>
    /// <param name="account">The mailbox name or id.</param>
    /// <param name="messageId">A message id from a search.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>Google's result.</returns>
    public Task<JsonElement> GetMessageAsync(
        string? account,
        string? messageId,
        CancellationToken ct = default
    )
    {
        if (string.IsNullOrWhiteSpace(messageId))
            throw new ToolException(
                "No message id was given. Retry with a message id from search_email."
            );
        return ReadAsync(
            account,
            "get_email_message",
            "get_message",
            new Dictionary<string, object?>
            {
                ["messageId"] = messageId.Trim(),
                ["messageFormat"] = "PLAIN_TEXT",
            },
            ct
        );
    }

    /// <summary>Revokes the sign-in at Google, deletes the stored token and forgets the mailbox. The access log stays.</summary>
    /// <param name="account">The mailbox name or id.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The name, and whether Google confirmed the revocation.</returns>
    public async Task<(string Account, bool RevokedAtGoogle)> DisconnectAsync(
        string? account,
        CancellationToken ct = default
    )
    {
        RequireConfigured();
        await using var core = await coreFactory.CreateDbContextAsync(ct);
        var (mailbox, me, caller) = await ResolveAsync(core, account, "disconnect_mailbox", ct);
        var revoked = false;
        try
        {
            revoked = await oauth.RevokeAsync(
                await secrets.ReadAsync(mailbox.TokenSecretId, ct),
                ct
            );
            await secrets.DeleteAsync(mailbox.TokenSecretId, ct);
        }
        catch (InvalidOperationException ex)
        {
            Log.Warning("Disconnecting a mailbox could not remove its token: {Reason}", ex.Message);
            throw new ToolException(
                $"The stored sign-in for '{mailbox.Alias}' could not be removed from Secrets Manager, so the mailbox is still listed. Next step: retry; if it keeps failing, the household administrator should check the gateway log.",
                ex
            );
        }
        core.ConnectedMailboxes.Remove(mailbox);
        await core.SaveChangesAsync(ct);
        await LogAsync(core, caller, mailbox.OwnerPersonId, "disconnect_mailbox", "allowed", 0);
        return (mailbox.Alias, revoked);
    }

    private async Task<JsonElement> ReadAsync(
        string? account,
        string tool,
        string googleTool,
        Dictionary<string, object?> arguments,
        CancellationToken ct
    )
    {
        RequireConfigured();
        await using var core = await coreFactory.CreateDbContextAsync(ct);
        var (mailbox, me, caller) = await ResolveAsync(core, account, tool, ct);
        var token = await oauth.AccessTokenAsync(
            await secrets.ReadAsync(options.ClientIdSecretId!, ct),
            await secrets.ReadAsync(options.ClientSecretId!, ct),
            await secrets.ReadAsync(mailbox.TokenSecretId, ct),
            ct
        );
        var result = await gmail.CallAsync(token, googleTool, arguments, ct);
        if (mailbox.OwnerPersonId != me)
            await LogAsync(core, caller, mailbox.OwnerPersonId, tool, "allowed", 1);
        return result;
    }

    private async Task SaveAsync(
        CoreDbContext core,
        PendingMailbox p,
        string refresh,
        CancellationToken ct
    )
    {
        var existing = await core.ConnectedMailboxes.FirstOrDefaultAsync(
            m =>
                m.Alias == p.Alias
                && m.IsShared == p.Shared
                && (p.Shared || m.OwnerPersonId == p.PersonId),
            ct
        );
        var secretId = await secrets.CreateAsync(
            $"sailfold-google-mailbox-{Guid.NewGuid():N}",
            refresh,
            ct
        );
        var old = existing?.TokenSecretId;
        try
        {
            if (existing is null)
                core.ConnectedMailboxes.Add(
                    new ConnectedMailbox
                    {
                        OwnerPersonId = p.PersonId,
                        Alias = p.Alias,
                        IsShared = p.Shared,
                        TokenSecretId = secretId,
                        ConnectedAt = clock.GetUtcNow(),
                    }
                );
            else
            {
                existing.TokenSecretId = secretId;
                existing.ConnectedAt = clock.GetUtcNow();
            }
            await core.SaveChangesAsync(ct);
        }
        catch
        {
            await DeleteQuietlyAsync(secretId);
            throw;
        }
        // The old token is only deleted, not revoked: revoking it at Google would also revoke the new one.
        if (old is not null)
            await DeleteQuietlyAsync(old);
        await LogAsync(
            core,
            new HouseholdCaller(p.Login, p.PersonId, p.PersonName),
            existing?.OwnerPersonId ?? p.PersonId,
            "connect_mailbox",
            "allowed",
            0
        );
    }

    private async Task DeleteQuietlyAsync(string secretId)
    {
        try
        {
            await secrets.DeleteAsync(secretId, CancellationToken.None);
        }
        catch (Exception ex)
        {
            Log.Warning(
                "An unused mailbox token {SecretId} could not be deleted; remove it in Secrets Manager: {Reason}",
                secretId,
                ex.Message
            );
        }
    }

    private async Task<(ConnectedMailbox Mailbox, Guid Me, HouseholdCaller Caller)> ResolveAsync(
        CoreDbContext core,
        string? account,
        string tool,
        CancellationToken ct
    )
    {
        var wanted = account?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(wanted))
            throw new ToolException(
                "No mailbox was named. Next step: call list_mailboxes and retry with one of those account names."
            );
        var (me, adult, caller) = await CallerAsync(core);
        var visible = await VisibleAsync(core, me, adult, ct);
        // The caller's own mailbox wins over a shared one of the same name; the shared one stays reachable by id.
        var match = visible.FirstOrDefault(m => m.Id.ToString() == wanted)
            ?? visible
                .Where(m => m.Alias == wanted)
                .OrderByDescending(m => m.OwnerPersonId == me)
                .FirstOrDefault();
        if (match is null)
        {
            await LogAsync(core, caller, null, tool, "denied", 0);
            throw new UnauthorizedAccessException(NotFound);
        }
        return (match, me, caller);
    }

    private static async Task<List<ConnectedMailbox>> VisibleAsync(
        CoreDbContext core,
        Guid me,
        bool adult,
        CancellationToken ct
    ) =>
        await core
            .ConnectedMailboxes.Where(m => m.OwnerPersonId == me || (adult && m.IsShared))
            .ToListAsync(ct);

    private static async Task<(Guid Me, bool Adult, HouseholdCaller Caller)> CallerAsync(
        CoreDbContext core
    )
    {
        var caller = await HouseholdAccess.ResolveCallerAsync(core);
        if (caller.PersonId is not { } me)
            throw new UnauthorizedAccessException(
                "This login is not linked to a person, so it has no mailboxes."
            );
        return (me, await HouseholdAccess.IsAdultAsync(core, me), caller);
    }

    private static Task LogAsync(
        CoreDbContext core,
        HouseholdCaller caller,
        Guid? subject,
        string tool,
        string outcome,
        int count
    ) => HouseholdAccess.WriteAccessLogAsync(core, caller, subject, Domain, tool, outcome, count);

    private void RequireConfigured()
    {
        if (!options.IsConfigured)
            throw new ToolException(
                "Google mailboxes are not set up on this server. Next step: the household administrator must configure Sailfold:Google (see 'Connect Google mailboxes' in docs/operations.md)."
            );
    }

    [GeneratedRegex(@"\A[a-z0-9-]{1,40}\z")]
    private static partial Regex AliasPattern();
}
