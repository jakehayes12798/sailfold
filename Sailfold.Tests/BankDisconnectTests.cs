using System.Security.Claims;
using System.Text.Json;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Gateway;
using Sailfold.Lens.Finance.Interfaces;
using Sailfold.Lens.Finance.Models;
using Sailfold.Lens.Finance.Services;
using Sailfold.Lens.Finance.Tools;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol;

namespace Sailfold.Tests;

/// <summary>
/// Disconnecting a bank through the server-owned prepare/confirm flow and the preview-then-confirm tool, with a fake provider and
/// a fake vault.
/// Covers ownership, shares, replay, provider failure, credential cleanup and retained history. Fixtures are synthetic.
/// </summary>
public sealed class BankDisconnectTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private const string Action = "disconnect_bank_connection";

    private static string Uid(string prefix) => prefix + "-" + Guid.NewGuid().ToString("N")[..10];

    private async Task<MobileSession> SessionFor(string login)
    {
        var parts = login.Split('|', 2);
        var identity = new ClaimsIdentity(
            [new Claim("iss", parts[0]), new Claim("sub", parts[1]), new Claim("sid", Uid("s"))],
            "test"
        );
        await using var db = fx.Core();
        return Assert.IsType<MobileSession>(
            await MobileSession.CheckAsync(
                db,
                new ClaimsPrincipal(identity),
                "sid",
                "android",
                default,
                null
            )
        );
    }

    private ConfirmedActionTools ActionsFor<TSession>(TSession session)
        where TSession : MemberSession
    {
        var context = new DefaultHttpContext();
        context.Features.Set(session);
        return new ConfirmedActionTools(
            fx.Get<IDbContextFactory<CoreDbContext>>(),
            new HttpContextAccessor { HttpContext = context },
            TimeProvider.System,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ConfirmedActionTools>.Instance,
            fx.Get<BankDisconnectService>()
        );
    }

    /// <summary>A person with one linked bank, one account and one saved transaction. The access token is in the fake vault.</summary>
    private async Task<(
        (Guid Id, string Login, string Name) Person,
        PlaidItem Item,
        string Token
    )> Linked()
    {
        var person = fx.NewPerson("Owner");
        var token = "access-" + Uid("tok");
        var secretId = await fx.Get<FakeTokenStore>().CreateAsync("t", token, default);
        PlaidItem item;
        await using (var db = fx.Finance())
        {
            item = new PlaidItem
            {
                HouseholdId = fx.HouseholdId,
                SubjectId = person.Id,
                ItemId = Uid("item"),
                AccessTokenSecretId = secretId,
                InstitutionName = Uid("Bank"),
            };
            db.PlaidItems.Add(item);
            await db.SaveChangesAsync();
        }
        var account = Uid("acc");
        await fx.Get<FinanceIngestor>()
            .RunAsync(
                item.HouseholdId,
                item.SubjectId,
                item.Id,
                new SyncPage(
                    [
                        new SourceTransaction(
                            Uid("t"),
                            account,
                            5m,
                            "USD",
                            new DateOnly(2026, 12, 1),
                            null,
                            "Cafe",
                            "Cafe",
                            "FOOD_AND_DRINK",
                            "FOOD_AND_DRINK_COFFEE",
                            false
                        ),
                    ],
                    [],
                    [],
                    "c1",
                    false
                ),
                [
                    new SourceAccount(
                        account,
                        "Checking",
                        null,
                        "0000",
                        "depository",
                        "checking",
                        10m,
                        10m,
                        "USD"
                    ),
                ],
                "test",
                default
            );
        fx.Get<FakeFinanceSource>().Reset();
        fx.Get<FakeTokenStore>().DeleteFailure = null;
        return (person, item, token);
    }

    private static async Task<(Guid Id, string Hash, Guid Key)> Prepare(
        ConfirmedActionTools actions,
        string target
    )
    {
        using var json = JsonDocument.Parse(await actions.Prepare(Action, default, target));
        var root = json.RootElement;
        return (
            root.GetProperty("proposalId").GetGuid(),
            root.GetProperty("hash").GetString()!,
            root.GetProperty("idempotencyKey").GetGuid()
        );
    }

    private static async Task<(string Outcome, string Receipt)> Confirm(
        ConfirmedActionTools actions,
        (Guid Id, string Hash, Guid Key) proposal
    )
    {
        var text = await actions.Confirm(proposal.Id, proposal.Hash, proposal.Key, default);
        using var json = JsonDocument.Parse(text);
        return (json.RootElement.GetProperty("outcome").GetString()!, text);
    }

    private async Task<PlaidItem> Reload(Guid id)
    {
        await using var db = fx.Finance();
        return await db.PlaidItems.AsNoTracking().SingleAsync(i => i.Id == id);
    }

    /// <summary>The owner disconnects: provider access is revoked, the credential is deleted, and saved history stays.</summary>
    [DbFact]
    public async Task Owner_disconnect_revokes_access_deletes_the_credential_and_keeps_history()
    {
        var (person, item, token) = await Linked();
        var source = fx.Get<FakeFinanceSource>();
        var vault = fx.Get<FakeTokenStore>();
        var secretId = item.AccessTokenSecretId;
        var actions = ActionsFor(await SessionFor(person.Login));
        using var scope = DbFixture.As(person.Login);

        using (var listed = JsonDocument.Parse(await actions.List()))
            Assert.Contains(listed.RootElement.EnumerateArray(), entry =>
                entry.GetProperty("action").GetString() == Action
            );
        var proposal = await Prepare(actions, item.ItemId);
        Assert.Empty(source.RemovedTokens);
        Assert.Equal(PlaidItem.Active, (await Reload(item.Id)).Status);

        var (outcome, _) = await Confirm(actions, proposal);

        Assert.Equal("applied", outcome);
        Assert.Equal([token], source.RemovedTokens);
        Assert.False(vault.Contains(secretId));
        var after = await Reload(item.Id);
        Assert.Equal(PlaidItem.Disconnected, after.Status);
        Assert.Equal("", after.AccessTokenSecretId);
        await using var db = fx.Finance();
        Assert.Equal(1, await db.Accounts.CountAsync(a => a.PlaidItemId == item.Id));
        Assert.Equal(
            1,
            await db.Transactions.CountAsync(t => t.SubjectId == person.Id && t.IsCurrent)
        );
        var log = await db.ChangeLog.SingleAsync(e =>
            e.Kind == "plaid_item" && e.Action == "disconnect" && e.RecordId == item.Id
        );
        Assert.DoesNotContain(token, log.Before + log.After);
        Assert.DoesNotContain(secretId, log.Before + log.After);

        // Reads still work for the history; a sync no longer reaches the provider.
        Assert.Contains(item.InstitutionName, await fx.Get<FinanceTools>().ListPlaidConnections());
        var calls = source.Calls;
        Assert.Empty(await fx.Get<PlaidWebLink>().SyncPersonAsync(null, null));
        Assert.Equal(calls, source.Calls);
        Assert.Equal(
            PlaidItem.Disconnected,
            (await fx.Get<PlaidWebLink>().SyncAsync(item.Id)).Status
        );
        Assert.Equal(calls, source.Calls);
    }

    /// <summary>An identical confirm returns the same receipt without a second provider call, and a new request on a finished disconnect is refused clearly.</summary>
    [DbFact]
    public async Task Repeated_confirm_returns_the_same_receipt_and_calls_the_provider_once()
    {
        var (person, item, _) = await Linked();
        var source = fx.Get<FakeFinanceSource>();
        var actions = ActionsFor(await SessionFor(person.Login));
        using var scope = DbFixture.As(person.Login);
        var proposal = await Prepare(actions, item.ItemId);

        var first = await Confirm(actions, proposal);
        var second = await Confirm(actions, proposal);

        Assert.Equal("applied", first.Outcome);
        Assert.Equal(first.Receipt, second.Receipt);
        Assert.Single(source.RemovedTokens);
        var again = await Assert.ThrowsAsync<McpException>(() =>
            actions.Prepare(Action, default, item.ItemId)
        );
        Assert.Contains("already disconnected", again.Message);
        Assert.Single(source.RemovedTokens);
    }

    /// <summary>
    /// The web app follows the same approval: only the sign-in that prepared it can confirm, and a repeated confirm returns the
    /// first receipt without a second provider call.
    /// </summary>
    [DbFact]
    public async Task Web_app_approval_is_bound_to_its_sign_in_and_runs_once()
    {
        var (person, item, _) = await Linked();
        var source = fx.Get<FakeFinanceSource>();
        var account = (await SessionFor(person.Login)).AccountId;
        var signIn = new BrowserSession(account, person.Id, Guid.NewGuid());
        using var scope = DbFixture.As(person.Login);
        var proposal = await Prepare(ActionsFor(signIn), item.ItemId);

        // Every HttpContextAccessor shares one context, so each session is set just before it is used.
        var otherSignIn = ActionsFor(new BrowserSession(account, person.Id, Guid.NewGuid()));
        var refused = await Assert.ThrowsAsync<McpException>(() => Confirm(otherSignIn, proposal));
        Assert.Contains("does not match this session", refused.Message);
        Assert.Empty(source.RemovedTokens);

        var browser = ActionsFor(signIn);
        var first = await Confirm(browser, proposal);
        var second = await Confirm(browser, proposal);

        Assert.Equal("applied", first.Outcome);
        Assert.Equal(first.Receipt, second.Receipt);
        Assert.Single(source.RemovedTokens);
    }

    /// <summary>A provider failure keeps the connection paused, records the cause, and permits a confirmed retry.</summary>
    [DbFact]
    public async Task Failed_provider_removal_pauses_the_connection_reports_it_and_can_be_retried()
    {
        var (person, item, token) = await Linked();
        var source = fx.Get<FakeFinanceSource>();
        var vault = fx.Get<FakeTokenStore>();
        var actions = ActionsFor(await SessionFor(person.Login));
        using var scope = DbFixture.As(person.Login);
        source.RemoveFailure = new FinanceSourceException(
            "INTERNAL_SERVER_ERROR",
            "Plaid returned INTERNAL_SERVER_ERROR"
        );

        var failed = await Confirm(actions, await Prepare(actions, item.ItemId));

        Assert.Equal("disconnect-pending", failed.Outcome);
        Assert.Contains("paused", failed.Receipt);
        var kept = await Reload(item.Id);
        Assert.Equal(PlaidItem.DisconnectPending, kept.Status);
        Assert.True(vault.Contains(kept.AccessTokenSecretId));
        Assert.Contains("INTERNAL_SERVER_ERROR", kept.LastError);
        Assert.DoesNotContain(token, kept.LastError);

        source.RemoveFailure = null;
        var retried = await Confirm(actions, await Prepare(actions, item.ItemId));

        Assert.Equal("applied", retried.Outcome);
        Assert.Equal(PlaidItem.Disconnected, (await Reload(item.Id)).Status);
        Assert.Equal(2, source.RemovedTokens.Count);
    }

    /// <summary>A lost removal response holds the connection until a new confirmation verifies the Item is gone.</summary>
    [DbFact]
    public async Task Provider_removes_item_but_response_is_lost_keeps_connection_disabled_until_retry()
    {
        var (person, item, _) = await Linked();
        var source = fx.Get<FakeFinanceSource>();
        var vault = fx.Get<FakeTokenStore>();
        var link = fx.Get<PlaidWebLink>();
        var secretId = item.AccessTokenSecretId;
        var actions = ActionsFor(await SessionFor(person.Login));
        using var scope = DbFixture.As(person.Login);
        var reconnectLink = await link.StartAsync(null, item.ItemId);
        var reconnectState = new Uri(reconnectLink.Url).Query["?state=".Length..];
        string? statusAtRemoval = null;
        source.AfterRemove = async _ =>
        {
            statusAtRemoval = (await Reload(item.Id)).Status;
            source.RemoveFailure = new FinanceSourceException(
                FinanceSourceException.ItemNotFound,
                "Plaid returned ITEM_NOT_FOUND"
            );
            throw new TimeoutException("Synthetic response lost after removal");
        };

        var proposal = await Prepare(actions, item.ItemId);
        var pending = await Confirm(actions, proposal);

        Assert.Equal(PlaidItem.DisconnectPending, statusAtRemoval);
        Assert.Equal("disconnect-pending", pending.Outcome);
        Assert.Contains("paused", pending.Receipt);
        Assert.Equal(PlaidItem.DisconnectPending, (await Reload(item.Id)).Status);
        Assert.True(vault.Contains(secretId));
        Assert.Equal(pending.Receipt, (await Confirm(actions, proposal)).Receipt);
        Assert.Single(source.RemovedTokens);
        var calls = source.Calls;
        Assert.Empty(await link.SyncPersonAsync(null, null));
        Assert.Equal(PlaidItem.DisconnectPending, (await link.SyncAsync(item.Id)).Status);
        var staleReconnect = await link.CompleteAsync(reconnectState, null, null, null);
        Assert.Equal(PlaidCallbackKind.Failed, staleReconnect.Kind);
        Assert.Contains("paused", staleReconnect.Message);
        Assert.Equal(calls, source.Calls);
        var reconnect = await Assert.ThrowsAsync<ToolException>(() =>
            link.StartAsync(null, item.ItemId)
        );
        Assert.Contains("disconnect", reconnect.Message, StringComparison.OrdinalIgnoreCase);

        var retried = await Confirm(actions, await Prepare(actions, item.ItemId));

        Assert.Equal("applied", retried.Outcome);
        Assert.Equal(2, source.RemovedTokens.Count);
        Assert.False(vault.Contains(secretId));
        Assert.Equal(PlaidItem.Disconnected, (await Reload(item.Id)).Status);
        await using var db = fx.Finance();
        Assert.Equal(1, await db.Accounts.CountAsync(a => a.PlaidItemId == item.Id));
        Assert.Equal(
            1,
            await db.Transactions.CountAsync(t => t.SubjectId == person.Id && t.IsCurrent)
        );
    }

    /// <summary>When the vault cannot delete, access is still revoked, the gap is reported, and a retry finishes the cleanup without revoking twice.</summary>
    [DbFact]
    public async Task Failed_credential_cleanup_is_reported_and_finished_by_a_retry()
    {
        var (person, item, _) = await Linked();
        var source = fx.Get<FakeFinanceSource>();
        var vault = fx.Get<FakeTokenStore>();
        var secretId = item.AccessTokenSecretId;
        var actions = ActionsFor(await SessionFor(person.Login));
        using var scope = DbFixture.As(person.Login);
        vault.DeleteFailure = new InvalidOperationException("vault unavailable");

        var proposal = await Prepare(actions, item.ItemId);
        var log = new RecordingSink();
        var previous = Serilog.Log.Logger;
        Serilog.Log.Logger = new Serilog.LoggerConfiguration().WriteTo.Sink(log).CreateLogger();
        (string Outcome, string Receipt) pending;
        try
        {
            var confirmed = await Confirm(actions, proposal);
            pending = (confirmed.Outcome, confirmed.Receipt);
        }
        finally
        {
            Serilog.Log.Logger = previous;
        }

        Assert.Equal("cleanup-pending", pending.Outcome);
        Assert.Contains(log.Lines, line =>
            line.Contains(item.Id.ToString()) && line.Contains("vault unavailable")
        );
        var mid = await Reload(item.Id);
        Assert.Equal(PlaidItem.Disconnected, mid.Status);
        Assert.Equal(secretId, mid.AccessTokenSecretId);
        Assert.Contains("retry the cleanup", mid.LastError);
        Assert.Single(source.RemovedTokens);

        vault.DeleteFailure = null;
        var done = await Confirm(actions, await Prepare(actions, item.ItemId));

        Assert.Equal("applied", done.Outcome);
        Assert.False(vault.Contains(secretId));
        var final = await Reload(item.Id);
        Assert.Equal("", final.AccessTokenSecretId);
        Assert.Null(final.LastError);
        Assert.Single(source.RemovedTokens);
    }

    /// <summary>A provider that no longer knows the Item (an earlier attempt that was not saved) counts as revoked.</summary>
    [DbFact]
    public async Task Provider_item_not_found_is_treated_as_already_revoked()
    {
        var (person, item, _) = await Linked();
        var actions = ActionsFor(await SessionFor(person.Login));
        using var scope = DbFixture.As(person.Login);
        fx.Get<FakeFinanceSource>().RemoveFailure = new FinanceSourceException(
            FinanceSourceException.ItemNotFound,
            "Plaid returned ITEM_NOT_FOUND"
        );

        var result = await Confirm(actions, await Prepare(actions, item.ItemId));

        Assert.Equal("applied", result.Outcome);
        Assert.Equal(PlaidItem.Disconnected, (await Reload(item.Id)).Status);
    }

    /// <summary>A stranger, a read-only share (even one that includes sensitive data) and a missing target cannot prepare, and the provider is never called.</summary>
    [DbFact]
    public async Task Strangers_and_shared_readers_cannot_disconnect()
    {
        var (owner, item, _) = await Linked();
        var stranger = fx.NewPerson("Stranger");
        var reader = fx.NewPerson("Reader");
        await using (var core = fx.Core())
        {
            core.AccessGrants.Add(
                new AccessGrant
                {
                    HouseholdId = fx.HouseholdId,
                    SubjectId = owner.Id,
                    GranteeId = reader.Id,
                    Domain = "finance",
                    IncludesSensitive = true,
                    CreatedBy = owner.Id,
                }
            );
            await core.SaveChangesAsync();
        }
        var source = fx.Get<FakeFinanceSource>();

        foreach (var caller in new[] { stranger, reader })
        {
            var actions = ActionsFor(await SessionFor(caller.Login));
            using var scope = DbFixture.As(caller.Login);
            var denied = await Assert.ThrowsAsync<McpException>(() =>
                actions.Prepare(Action, default, item.ItemId)
            );
            Assert.Contains("list_plaid_connections", denied.Message);
            Assert.DoesNotContain(item.InstitutionName, denied.Message);
            await Assert.ThrowsAsync<McpException>(() =>
                actions.Prepare(Action, default, Uid("unknown-item"))
            );
        }
        var ownerActions = ActionsFor(await SessionFor(owner.Login));
        using (DbFixture.As(owner.Login))
        {
            var missing = await Assert.ThrowsAsync<McpException>(() =>
                ownerActions.Prepare(Action, default, null)
            );
            Assert.Contains("itemId", missing.Message);
        }

        Assert.Empty(source.RemovedTokens);
        Assert.Equal(PlaidItem.Active, (await Reload(item.Id)).Status);
        await using var db = fx.Core();
        Assert.True(
            await db.AccessLog.AnyAsync(e =>
                e.CallerPersonId == reader.Id
                && e.SubjectId == owner.Id
                && e.Tool == Action
                && e.Outcome == "denied"
            )
        );
    }

    /// <summary>A proposal prepared by the owner cannot be confirmed by another person, even a reader of the share.</summary>
    [DbFact]
    public async Task Another_person_cannot_confirm_the_owners_proposal()
    {
        var (owner, item, _) = await Linked();
        var other = fx.NewPerson("Other");
        var ownerActions = ActionsFor(await SessionFor(owner.Login));
        ConfirmedActionTools otherActions;
        (Guid Id, string Hash, Guid Key) proposal;
        using (DbFixture.As(owner.Login))
            proposal = await Prepare(ownerActions, item.ItemId);
        otherActions = ActionsFor(await SessionFor(other.Login));
        using (DbFixture.As(other.Login))
            await Assert.ThrowsAsync<McpException>(() =>
                otherActions.Confirm(proposal.Id, proposal.Hash, proposal.Key, default)
            );

        Assert.Empty(fx.Get<FakeFinanceSource>().RemovedTokens);
        Assert.Equal(PlaidItem.Active, (await Reload(item.Id)).Status);
    }

    /// <summary>An active guardian can disconnect a child's bank, as they can link it.</summary>
    [DbFact]
    public async Task Active_guardian_can_disconnect_a_childs_bank()
    {
        var (child, item, _) = await Linked();
        var guardian = fx.NewPerson("Guardian");
        await using (var core = fx.Core())
        {
            core.Guardianships.Add(
                new Guardianship
                {
                    HouseholdId = fx.HouseholdId,
                    GuardianId = guardian.Id,
                    ChildId = child.Id,
                    StartsOn = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1),
                }
            );
            await core.SaveChangesAsync();
        }
        var actions = ActionsFor(await SessionFor(guardian.Login));
        using var scope = DbFixture.As(guardian.Login);

        var result = await Confirm(actions, await Prepare(actions, item.ItemId));

        Assert.Equal("applied", result.Outcome);
        Assert.Equal(PlaidItem.Disconnected, (await Reload(item.Id)).Status);
    }

    /// <summary>A disconnected connection cannot be reconnected with its revoked credential.</summary>
    [DbFact]
    public async Task Disconnected_connection_cannot_be_reconnected()
    {
        var (person, item, _) = await Linked();
        var actions = ActionsFor(await SessionFor(person.Login));
        using var scope = DbFixture.As(person.Login);
        await Confirm(actions, await Prepare(actions, item.ItemId));

        var error = await Assert.ThrowsAsync<McpException>(() =>
            fx.Get<FinanceTools>().StartPlaidLink(null, item.ItemId)
        );

        Assert.Contains("start_plaid_link", error.Message);
    }

    private async Task<JsonElement> Tool(string itemId, bool confirm = false, string? code = null)
    {
        using var json = JsonDocument.Parse(
            await fx.Get<FinanceTools>().DisconnectBankConnection(itemId, confirm, code)
        );
        return json.RootElement.Clone();
    }

    /// <summary>The direct tool changes nothing on preview, then disconnects with the returned code and keeps history.</summary>
    [DbFact]
    public async Task Tool_previews_without_changing_then_disconnects_with_the_code()
    {
        var (person, item, token) = await Linked();
        var source = fx.Get<FakeFinanceSource>();
        using var scope = DbFixture.As(person.Login);

        var preview = await Tool(item.ItemId);

        Assert.False(preview.GetProperty("disconnected").GetBoolean());
        Assert.Contains(item.InstitutionName, preview.GetProperty("effect").GetString());
        Assert.DoesNotContain(token, preview.GetRawText());
        Assert.Empty(source.RemovedTokens);
        Assert.Equal(PlaidItem.Active, (await Reload(item.Id)).Status);

        var done = await Tool(item.ItemId, true, preview.GetProperty("previewCode").GetString());

        Assert.True(done.GetProperty("disconnected").GetBoolean());
        Assert.Equal([token], source.RemovedTokens);
        Assert.Equal(PlaidItem.Disconnected, (await Reload(item.Id)).Status);
        await using var db = fx.Finance();
        Assert.Equal(1, await db.Accounts.CountAsync(a => a.PlaidItemId == item.Id));
        var again = await Assert.ThrowsAsync<McpException>(() => Tool(item.ItemId, true, "x"));
        Assert.Contains("already disconnected", again.Message);
        Assert.Single(source.RemovedTokens);
    }

    /// <summary>A missing code, a wrong one and another connection's code are all refused with the next step.</summary>
    [DbFact]
    public async Task Tool_refuses_to_confirm_without_the_current_code()
    {
        var (other, otherItem, _) = await Linked();
        string otherCode;
        using (DbFixture.As(other.Login))
            otherCode = (await Tool(otherItem.ItemId)).GetProperty("previewCode").GetString()!;
        var (person, item, _) = await Linked();
        using var scope = DbFixture.As(person.Login);

        foreach (var code in new[] { null, "", "0000000000000000", otherCode })
        {
            var refused = await Assert.ThrowsAsync<McpException>(() =>
                Tool(item.ItemId, true, code)
            );
            Assert.Contains("without confirm", refused.Message);
        }

        Assert.Empty(fx.Get<FakeFinanceSource>().RemovedTokens);
        Assert.Equal(PlaidItem.Active, (await Reload(item.Id)).Status);
    }

    /// <summary>After an unconfirmed removal the old code is stale, and a new preview finishes the disconnect.</summary>
    [DbFact]
    public async Task Tool_retries_an_unconfirmed_removal_only_with_a_new_preview()
    {
        var (person, item, _) = await Linked();
        var source = fx.Get<FakeFinanceSource>();
        using var scope = DbFixture.As(person.Login);
        source.RemoveFailure = new FinanceSourceException(
            "INTERNAL_SERVER_ERROR",
            "Plaid returned INTERNAL_SERVER_ERROR"
        );
        var first = (await Tool(item.ItemId)).GetProperty("previewCode").GetString();

        var pending = await Tool(item.ItemId, true, first);

        Assert.False(pending.GetProperty("disconnected").GetBoolean());
        Assert.Equal("DisconnectPending", pending.GetProperty("outcome").GetString());
        source.RemoveFailure = null;
        await Assert.ThrowsAsync<McpException>(() => Tool(item.ItemId, true, first));
        var next = (await Tool(item.ItemId)).GetProperty("previewCode").GetString();
        Assert.True((await Tool(item.ItemId, true, next)).GetProperty("disconnected").GetBoolean());
    }

    /// <summary>A guardian can use the tool for a child's bank; a stranger and a Finance share can neither preview nor disconnect.</summary>
    [DbFact]
    public async Task Tool_allows_a_guardian_and_refuses_shares_and_strangers()
    {
        var (child, item, _) = await Linked();
        var guardian = fx.NewPerson("Guardian");
        var reader = fx.NewPerson("Reader");
        var stranger = fx.NewPerson("Stranger");
        await using (var core = fx.Core())
        {
            core.Guardianships.Add(
                new Guardianship
                {
                    HouseholdId = fx.HouseholdId,
                    GuardianId = guardian.Id,
                    ChildId = child.Id,
                    StartsOn = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1),
                }
            );
            core.AccessGrants.Add(
                new AccessGrant
                {
                    HouseholdId = fx.HouseholdId,
                    SubjectId = child.Id,
                    GranteeId = reader.Id,
                    Domain = "finance",
                    IncludesSensitive = true,
                    CreatedBy = child.Id,
                }
            );
            await core.SaveChangesAsync();
        }
        foreach (var caller in new[] { reader, stranger })
        {
            using var denied = DbFixture.As(caller.Login);
            var error = await Assert.ThrowsAsync<McpException>(() => Tool(item.ItemId));
            Assert.DoesNotContain(item.InstitutionName, error.Message);
        }
        Assert.Empty(fx.Get<FakeFinanceSource>().RemovedTokens);

        using var scope = DbFixture.As(guardian.Login);
        var code = (await Tool(item.ItemId)).GetProperty("previewCode").GetString();
        Assert.True((await Tool(item.ItemId, true, code)).GetProperty("disconnected").GetBoolean());
    }

    private sealed class RecordingSink : Serilog.Core.ILogEventSink
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Lines { get; } = new();

        public void Emit(Serilog.Events.LogEvent logEvent) =>
            Lines.Enqueue(logEvent.RenderMessage());
    }
}
