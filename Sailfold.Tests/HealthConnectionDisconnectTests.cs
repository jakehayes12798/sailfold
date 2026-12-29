using System.Text.Json;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Lens.Health;
using Sailfold.Lens.Health.Models;
using Sailfold.Lens.Health.Services;
using Sailfold.Lens.Health.Tools;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Tests;

/// <summary>Disconnecting one health system connection, over the same synthetic sign-in the connect tests use.</summary>
public partial class HealthSystemSignInTests
{
    private sealed record Connected(
        Setup Setup,
        Guid Person,
        string Login,
        string Name,
        Provider Provider,
        HealthSyncGate Gate,
        HealthConnectionDisconnectService Disconnect
    );

    private HealthConnectionDisconnectService DisconnectService(Setup s, HealthSyncGate gate) =>
        new(
            fx.Get<IDbContextFactory<HealthDbContext>>(),
            fx.Get<IDbContextFactory<CoreDbContext>>(),
            fx.Get<AccessService>(),
            s.Tokens,
            gate,
            s.Store
        );

    private static async Task SignInAsync(Setup s, string login, string person, string provider)
    {
        using var _ = DbFixture.As(login);
        var started = await s.Web.StartAsync(person, provider, "example-health");
        var result = await s.Web.CompleteAsync(Query(started.Url)["state"], "c", null);
        Assert.Equal(HealthCallbackKind.Connected, result.Kind);
    }

    private async Task<Connected> ConnectedPerson(Func<Dictionary<string, string>, HttpResponseMessage>? token = null)
    {
        var (me, login, name) = fx.NewPerson();
        var provider = await NewProvider();
        var gate = new HealthSyncGate("Global\\Sailfold.Tests." + Guid.NewGuid().ToString("N"));
        var s = Make(token, gate: gate);
        await SignInAsync(s, login, "me", provider.Name);
        return new Connected(s, me, login, name, provider, gate, DisconnectService(s, gate));
    }

    private async Task<HealthConnection?> Connection(Guid person, Guid provider)
    {
        await using var db = fx.Health();
        return await db.HealthConnections.AsNoTracking()
            .SingleOrDefaultAsync(c => c.SubjectId == person && c.ProviderId == provider);
    }

    private async Task<(int Resources, int Documents, int Runs)> Imported(Guid person)
    {
        await using var db = fx.Health();
        return (
            await db.Resources.CountAsync(r => r.SubjectId == person),
            await db.SourceDocuments.CountAsync(d => d.SubjectId == person),
            await db.IngestRuns.CountAsync(r => r.SubjectId == person)
        );
    }

    [DbFact]
    public async Task A_preview_changes_nothing_and_a_missing_or_wrong_code_is_refused()
    {
        var c = await ConnectedPerson();
        using var _ = DbFixture.As(c.Login);

        var preview = await c.Disconnect.PreviewAsync(c.Person, c.Provider.Name);
        Assert.NotNull(preview);
        Assert.Equal(c.Provider.Name, preview.Provider);
        foreach (var code in new[] { null, "0000000000000000" })
        {
            var refused = await Assert.ThrowsAsync<ToolException>(() =>
                c.Disconnect.DisconnectAsync(c.Person, c.Provider.Name, code)
            );
            Assert.Contains("Preview again", refused.Message);
        }

        var row = await Connection(c.Person, c.Provider.Id);
        Assert.Equal(HealthConnection.Active, row!.Status);
        Assert.True(c.Setup.Tokens.Values.ContainsKey(row.RefreshTokenSecretId));

        var tool = await fx.Get<HealthTools>().DisconnectHealthConnection("me", c.Provider.Name);
        var json = JsonSerializer.Deserialize<JsonElement>(tool);
        Assert.Equal(preview.Code, json.GetProperty("previewCode").GetString());
        Assert.Contains("revoke", json.GetProperty("effect").GetString());
        Assert.NotNull(await Connection(c.Person, c.Provider.Id));
    }

    [DbFact]
    public async Task Disconnecting_removes_only_that_connection_keeps_records_and_the_same_system_can_be_connected_again()
    {
        var patient = "first-" + Guid.NewGuid().ToString("N");
        var c = await ConnectedPerson(_ => Granted(patient));
        var other = await NewProvider();
        await using (var db = fx.Health())
        {
            db.HealthConnections.Add(new HealthConnection
            {
                SubjectId = c.Person,
                ProviderId = other.Id,
                FhirBase = "https://other.example.test/R4",
                PatientFhirId = "other-" + Guid.NewGuid().ToString("N"),
                RefreshTokenSecretId = "other-secret",
            });
            await db.SaveChangesAsync();
        }
        c.Setup.Tokens.Values["other-secret"] = "other-token";
        var secret = (await Connection(c.Person, c.Provider.Id))!.RefreshTokenSecretId;
        var before = await Imported(c.Person);
        Assert.True(before.Resources > 0 && before.Documents > 0);

        using var _ = DbFixture.As(c.Login);
        var code = (await c.Disconnect.PreviewAsync(c.Person, c.Provider.Name))!.Code;
        var result = await c.Disconnect.DisconnectAsync(c.Person, c.Provider.Name, code);

        Assert.True(result.Complete);
        Assert.Null(await Connection(c.Person, c.Provider.Id));
        Assert.False(c.Setup.Tokens.Values.ContainsKey(secret));
        Assert.NotNull(await Connection(c.Person, other.Id));
        Assert.Equal("other-token", c.Setup.Tokens.Values["other-secret"]);
        Assert.Equal(before, await Imported(c.Person));
        var again = await c.Disconnect.DisconnectAsync(c.Person, c.Provider.Name, code);
        Assert.True(again.Complete);
        Assert.Contains("nothing to disconnect", again.Message);

        // A new connection may name a different patient, and the old code does not apply to it.
        patient = "second-" + Guid.NewGuid().ToString("N");
        await SignInAsync(c.Setup, c.Login, "me", c.Provider.Name);
        Assert.Equal(patient, (await Connection(c.Person, c.Provider.Id))!.PatientFhirId);
        await Assert.ThrowsAsync<ToolException>(() =>
            c.Disconnect.DisconnectAsync(c.Person, c.Provider.Name, code)
        );
        await using var core = fx.Core();
        Assert.True(await core.AccessLog.AnyAsync(l =>
            l.SubjectId == c.Person && l.Tool == HealthConnectionDisconnectService.ToolName && l.Outcome == "allowed"));
    }

    [DbFact]
    public async Task A_guardian_can_disconnect_a_child_but_a_share_holder_and_a_stranger_cannot()
    {
        var (child, _, childName) = fx.NewPerson("Child");
        var (parent, parentLogin, _) = fx.NewPerson("Parent");
        var (friend, friendLogin, _) = fx.NewPerson("Friend");
        var (_, strangerLogin, _) = fx.NewPerson("Stranger");
        await Guardian(parent, child);
        var provider = await NewProvider();
        var gate = new HealthSyncGate("Global\\Sailfold.Tests." + Guid.NewGuid().ToString("N"));
        var s = Make(gate: gate);
        await SignInAsync(s, parentLogin, childName, provider.Name);
        await using (var core = fx.Core())
        {
            core.AccessGrants.Add(new AccessGrant
            {
                SubjectId = child,
                GranteeId = friend,
                Domain = "health",
                IncludesSensitive = true,
                CreatedBy = parent,
            });
            await core.SaveChangesAsync();
        }
        var service = DisconnectService(s, gate);

        foreach (var login in new[] { friendLogin, strangerLogin })
        {
            using var _ = DbFixture.As(login);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.PreviewAsync(child, provider.Name));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                service.DisconnectAsync(child, provider.Name, "0000000000000000"));
        }
        Assert.NotNull(await Connection(child, provider.Id));
        await using (var core = fx.Core())
            Assert.True(await core.AccessLog.AnyAsync(l =>
                l.SubjectId == child && l.CallerPersonId == friend
                && l.Tool == HealthConnectionDisconnectService.ToolName && l.Outcome == "denied"));

        using var scope = DbFixture.As(parentLogin);
        var preview = await service.PreviewAsync(child, provider.Name);
        Assert.True((await service.DisconnectAsync(child, provider.Name, preview!.Code)).Complete);
        Assert.Null(await Connection(child, provider.Id));
    }

    [DbFact]
    public async Task A_disconnection_is_refused_while_a_sync_runs()
    {
        var c = await ConnectedPerson();
        using var _ = DbFixture.As(c.Login);
        var code = (await c.Disconnect.PreviewAsync(c.Person, c.Provider.Name))!.Code;

        using (await c.Gate.TryEnterAsync(TimeSpan.Zero))
        {
            var refused = await Assert.ThrowsAsync<HealthSyncRunningException>(() =>
                c.Disconnect.DisconnectAsync(c.Person, c.Provider.Name, code));
            Assert.Contains("sync is running", refused.Message);
        }

        Assert.Equal(HealthConnection.Active, (await Connection(c.Person, c.Provider.Id))!.Status);
    }

    [DbFact]
    public async Task A_token_that_cannot_be_destroyed_stops_the_sync_and_a_repeat_finishes()
    {
        var c = await ConnectedPerson();
        var row = (await Connection(c.Person, c.Provider.Id))!;
        using var _ = DbFixture.As(c.Login);
        var code = (await c.Disconnect.PreviewAsync(c.Person, c.Provider.Name))!.Code;
        c.Setup.Tokens.FailDelete = true;

        var failed = await c.Disconnect.DisconnectAsync(c.Person, c.Provider.Name, code);

        Assert.False(failed.Complete);
        Assert.Contains("NOT complete", failed.Message);
        Assert.Equal(HealthConnection.Disconnecting, (await Connection(c.Person, c.Provider.Id))!.Status);
        var synced = await new HealthSystemConnector(
            fx.Get<IDbContextFactory<HealthDbContext>>(), fx.Get<HealthImporter>(), c.Setup.Tokens
        ).SyncAllAsync(new HttpClient(c.Setup.Server, disposeHandler: false), "client-1", null, default);
        Assert.DoesNotContain(synced, r => r.ConnectionId == row.Id);
        var listed = (await fx.Get<ProviderDirectory>().ListAsync()).Connections.Single(x => x.ConnectionId == row.Id);
        Assert.False(listed.NeedsSignIn);
        Assert.Contains(HealthConnectionDisconnectService.ToolName, listed.LastError);

        c.Setup.Tokens.FailDelete = false;
        var done = await c.Disconnect.DisconnectAsync(c.Person, c.Provider.Name, code);

        Assert.True(done.Complete);
        Assert.Null(await Connection(c.Person, c.Provider.Id));
        Assert.False(c.Setup.Tokens.Values.ContainsKey(row.RefreshTokenSecretId));
    }

    [DbFact]
    public async Task A_pending_sign_in_link_is_cancelled_by_disconnecting()
    {
        var c = await ConnectedPerson();
        using var _ = DbFixture.As(c.Login);
        var state = Query((await c.Setup.Web.StartAsync("me", c.Provider.Name, "example-health")).Url)["state"];
        var code = (await c.Disconnect.PreviewAsync(c.Person, c.Provider.Name))!.Code;
        await c.Disconnect.DisconnectAsync(c.Person, c.Provider.Name, code);

        var result = await c.Setup.Web.CompleteAsync(state, "c", null);

        Assert.Equal(HealthCallbackKind.Expired, result.Kind);
        Assert.Null(await Connection(c.Person, c.Provider.Id));
    }

    [DbFact]
    public async Task A_sign_in_already_returning_is_not_finished_after_a_disconnection()
    {
        Func<Task>? during = null;
        var patient = "during-" + Guid.NewGuid().ToString("N");
        var c = await ConnectedPerson(_ =>
        {
            during?.Invoke().GetAwaiter().GetResult();
            return Granted(patient);
        });
        using var scope = DbFixture.As(c.Login);
        var state = Query((await c.Setup.Web.StartAsync("me", c.Provider.Name, "example-health")).Url)["state"];
        var code = (await c.Disconnect.PreviewAsync(c.Person, c.Provider.Name))!.Code;
        during = () => Task.Run(() => c.Disconnect.DisconnectAsync(c.Person, c.Provider.Name, code));

        var result = await c.Setup.Web.CompleteAsync(state, "c", null);

        Assert.Equal(HealthCallbackKind.Failed, result.Kind);
        Assert.Contains("disconnected while you were signing in", result.Message);
        Assert.Null(await Connection(c.Person, c.Provider.Id));
    }

    /// <summary>A disconnection made by a process that cannot reach the waiting sign-ins still stops them from reconnecting.</summary>
    /// <returns>A task that completes when the checks have run.</returns>
    [DbFact]
    public async Task A_sign_in_is_not_finished_after_another_process_disconnected()
    {
        var c = await ConnectedPerson();
        using var _ = DbFixture.As(c.Login);
        var state = Query((await c.Setup.Web.StartAsync("me", c.Provider.Name, "example-health")).Url)["state"];
        var elsewhere = new HealthConnectionDisconnectService(
            fx.Get<IDbContextFactory<HealthDbContext>>(),
            fx.Get<IDbContextFactory<CoreDbContext>>(),
            fx.Get<AccessService>(),
            c.Setup.Tokens,
            new HealthSyncGate("Local\\Sailfold.Test." + Guid.NewGuid().ToString("N"))
        );
        var code = (await elsewhere.PreviewAsync(c.Person, c.Provider.Name))!.Code;
        await elsewhere.DisconnectAsync(c.Person, c.Provider.Name, code);

        var result = await c.Setup.Web.CompleteAsync(state, "c", null);

        Assert.Equal(HealthCallbackKind.Failed, result.Kind);
        Assert.Contains("disconnected while you were signing in", result.Message);
        Assert.Null(await Connection(c.Person, c.Provider.Id));
    }
}
