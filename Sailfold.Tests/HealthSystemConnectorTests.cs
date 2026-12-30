using System.Net;
using System.Text;
using System.Text.Json;
using Sailfold.Data;
using Sailfold.Lens.Health;
using Sailfold.Lens.Health.Models;
using Sailfold.Lens.Health.Services;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Tests;

/// <summary>Refreshing saved Epic sign-ins without a person present. The Epic server and Secrets Manager are stubbed; fixtures are synthetic.</summary>
public class HealthSystemConnectorTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private const string Base = "https://fhir.example.org/api/FHIR/R4";

    private sealed class MemoryStore : IRefreshTokenStore
    {
        public Task DeleteAsync(string secretId, CancellationToken ct) => Task.CompletedTask;

        public Dictionary<string, string> Values { get; } = [];
        public bool FailWrites { get; set; }

        public Task<string> CreateAsync(string name, string value, CancellationToken ct)
        {
            var id = Guid.NewGuid().ToString();
            Values[id] = value;
            return Task.FromResult(id);
        }

        public Task<string> ReadAsync(string secretId, CancellationToken ct) =>
            Task.FromResult(Values[secretId]);

        public Task WriteAsync(string secretId, string value, CancellationToken ct)
        {
            if (FailWrites)
                throw new InvalidOperationException(@"bws stderr at C:\synthetic\host\path");
            Values[secretId] = value;
            return Task.CompletedTask;
        }
    }

    /// <summary>A stand-in Epic: discovery, a token endpoint driven by <paramref name="token"/> (given the form), and a FHIR API that returns one active medication.</summary>
    private sealed class Epic(
        Func<Dictionary<string, string>, HttpResponseMessage> token,
        Func<Uri, HttpResponseMessage?>? fhir = null
    ) : HttpMessageHandler
    {
        public List<Dictionary<string, string>> TokenRequests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken ct
        )
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/.well-known/smart-configuration"))
                return Json(
                    "{\"authorization_endpoint\":\""
                        + Base
                        + "/auth\",\"token_endpoint\":\"https://fhir.example.org/oauth2/token\"}"
                );
            if (path.EndsWith("/oauth2/token"))
            {
                var form = (await request.Content!.ReadAsStringAsync(ct))
                    .Split('&')
                    .Select(p => p.Split('=', 2))
                    .ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
                TokenRequests.Add(form);
                return token(form);
            }
            if (fhir?.Invoke(request.RequestUri!) is { } overridden)
                return overridden;
            // Each person's record differs, as real ones do (the importer refuses a byte-identical file for a second person).
            var who = request.Headers.Authorization?.Parameter;
            return Json(
                path.EndsWith("/MedicationRequest")
                    ? "{\"resourceType\":\"Bundle\",\"entry\":[{\"resource\":{\"resourceType\":\"MedicationRequest\",\"id\":\"m-"
                        + who
                        + "\",\"status\":\"active\",\"intent\":\"order\",\"medicationCodeableConcept\":{\"text\":\"Amlodipine 5 MG\"},\"authoredOn\":\"2024-01-01\"}}]}"
                    : "{\"resourceType\":\"Bundle\",\"entry\":[]}"
            );
        }
    }

    private static HttpResponseMessage Json(
        string body,
        HttpStatusCode status = HttpStatusCode.OK
    ) => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Granted(string access, string? refresh) =>
        Json(
            "{\"access_token\":\""
                + access
                + "\",\"expires_in\":3600,\"patient\":\"pat1\""
                + (refresh is null ? "" : ",\"refresh_token\":\"" + refresh + "\"")
                + "}"
        );

    private async Task<(HealthConnection Conn, Guid Person)> Connection(
        MemoryStore store,
        string refresh,
        string? clientSecretId = null,
        string? clientId = null,
        bool publicClient = false
    )
    {
        var person = fx.NewPerson();
        await using var db = fx.Health();
        var provider = new Provider
        {
            Name = "Epic-" + Guid.NewGuid().ToString("N")[..8],
            DefaultSensitivity = Sensitivity.Standard,
        };
        db.Providers.Add(provider);
        var secret = await store.CreateAsync("t", refresh, default);
        var conn = new HealthConnection
        {
            SubjectId = person.Id,
            ProviderId = provider.Id,
            FhirBase = Base,
            PatientFhirId = "pat1",
            RefreshTokenSecretId = secret,
            ClientSecretId = clientSecretId,
            ClientId = clientId,
            PublicClient = publicClient,
        };
        db.HealthConnections.Add(conn);
        await db.SaveChangesAsync();
        return (conn, person.Id);
    }

    private async Task Reset()
    {
        await using var db = fx.Health();
        await db.HealthConnections.ExecuteDeleteAsync();
    }

    private HealthSystemConnector Connector(MemoryStore store) =>
        new(
            fx.Get<IDbContextFactory<HealthDbContext>>(),
            fx.Get<HealthImporter>(),
            store
        );

    /// <summary>The message names what could not be read and where to look, and repeats nothing the secrets reader said.</summary>
    private static void AssertNoSecretsDetail(string? message)
    {
        Assert.NotNull(message);
        Assert.Contains("Secrets Manager", message);
        Assert.Contains("reference", message);
        Assert.DoesNotContain("synthetic", message);
        Assert.DoesNotContain("stderr", message);
    }

    /// <summary>A reconnect that signs in another patient leaves the saved token and connection as they were.</summary>
    [DbFact]
    public async Task A_reconnect_that_signs_in_a_different_patient_is_refused_and_changes_nothing()
    {
        await Reset();
        var store = new MemoryStore();
        var (conn, person) = await Connection(store, "synthetic-old-token");
        await using var db = fx.Health();
        var provider = await db.Providers.AsNoTracking().FirstAsync(p => p.Id == conn.ProviderId);
        var server = new Epic(_ => Granted("unused", "unused"));

        var error = await Assert.ThrowsAsync<HealthPatientMismatchException>(() =>
            Connector(store).CompleteConnectionAsync(
                new HttpClient(server),
                Base,
                new SmartFhirSync.SmartTokens("synthetic-access", "synthetic-new-token", "pat2", default),
                person,
                provider,
                default
            )
        );

        Assert.Contains("different patient", error.Message);
        Assert.DoesNotContain("pat2", error.Message);
        Assert.Equal("synthetic-old-token", store.Values[conn.RefreshTokenSecretId]);
        Assert.Equal("pat1", (await Reload(conn.Id)).PatientFhirId);
    }

    /// <summary>A portal patient already connected for one person cannot be connected for another, and nothing is kept.</summary>
    [DbFact]
    public async Task A_patient_already_connected_for_another_person_is_refused_and_nothing_is_stored()
    {
        await Reset();
        var store = new MemoryStore();
        var (conn, _) = await Connection(store, "synthetic-first-token");
        var (person, provider) = await PersonAndProvider();
        var server = new Epic(_ => Granted("unused", "unused"));

        var error = await Assert.ThrowsAsync<HealthPatientInUseException>(() =>
            Connector(store).CompleteConnectionAsync(
                new HttpClient(server),
                Base + "/",
                Tokens("synthetic-access", "synthetic-second-token"),
                person,
                provider,
                default
            )
        );

        Assert.Contains("another person", error.Message);
        Assert.DoesNotContain("pat1", error.Message);
        Assert.Equal("synthetic-first-token", Assert.Single(store.Values).Value);
        await using var db = fx.Health();
        Assert.Equal(conn.Id, (await db.HealthConnections.SingleAsync()).Id);
        Assert.False(await db.Resources.AnyAsync(x => x.SubjectId == person));
    }

    /// <summary>Patient ids are only unique within one health system, so the same id at another system is someone else.</summary>
    [DbFact]
    public async Task The_same_patient_id_at_another_health_system_can_be_connected()
    {
        await Reset();
        var store = new MemoryStore();
        await Connection(store, "synthetic-first-token");
        var (person, provider) = await PersonAndProvider();

        await Connector(store).CompleteConnectionAsync(
            new HttpClient(new Epic(_ => Granted("unused", "unused"))),
            "https://other.example.net/R4",
            Tokens("tok-" + Guid.NewGuid().ToString("N"), "synthetic-second-token"),
            person,
            provider,
            default,
            trustedAuthorizationHost: "fhir.example.org"
        );

        await using var db = fx.Health();
        Assert.Equal(2, await db.HealthConnections.CountAsync());
    }

    /// <summary>A scheduled refresh whose token names another patient imports nothing and asks for a new sign-in.</summary>
    [DbFact]
    public async Task A_refresh_that_signs_in_a_different_patient_imports_nothing_and_needs_a_reconnect()
    {
        await Reset();
        var store = new MemoryStore();
        var (conn, _) = await Connection(store, "synthetic-old-token");
        var fhirReads = 0;
        var server = new Epic(
            _ => Json("""{"access_token":"a","expires_in":3600,"patient":"pat2","refresh_token":"synthetic-new-token"}"""),
            _ =>
            {
                fhirReads++;
                return null;
            }
        );

        var result = Assert.Single(await Connector(store).SyncAllAsync(new HttpClient(server), "client-1", null, default));

        Assert.False(result.Succeeded);
        Assert.Equal(0, fhirReads);
        Assert.Equal("synthetic-old-token", store.Values[conn.RefreshTokenSecretId]);
        var row = await Reload(conn.Id);
        Assert.Equal(HealthConnection.NeedsReconnect, row.Status);
        Assert.Contains("different patient", row.LastError);
        Assert.Null(row.LastSyncedAt);
    }

    private async Task<HealthConnection> Reload(Guid id)
    {
        await using var db = fx.Health();
        return await db.HealthConnections.AsNoTracking().FirstAsync(c => c.Id == id);
    }

    /// <summary>An import that fails leaves no plaintext copy of the fetched record in the Pending folder.</summary>
    [DbFact]
    public async Task A_failed_portal_import_leaves_no_staged_file()
    {
        var first = fx.NewPerson();
        var second = fx.NewPerson();
        var provider = fx.NewHealthProvider("Synthetic Portal " + Guid.NewGuid().ToString("N")[..8]);
        await using (var db = fx.Health())
        {
            db.Providers.Add(provider);
            await db.SaveChangesAsync();
        }
        var document = Encoding.UTF8.GetBytes("<synthetic>" + Guid.NewGuid() + "</synthetic>");
        var fetched = new SmartFhirFetch([], [], [new SmartFhirDocument("doc1", document)]);
        var connector = Connector(new MemoryStore());
        await connector.ImportAsync(first.Id, provider, fetched);

        // The same document for a second person is refused, part-way through the import.
        await Assert.ThrowsAnyAsync<Exception>(() =>
            connector.ImportAsync(second.Id, provider, fetched)
        );

        Assert.Empty(
            Directory.GetFiles(Path.Combine(fx.DocumentRoot, "Pending"), "health-portal-*")
        );
    }

    [DbFact]
    public async Task A_refresh_saves_the_rotated_token_imports_the_record_and_marks_the_sync()
    {
        await Reset();
        var store = new MemoryStore();
        var (conn, person) = await Connection(store, "old-refresh");
        var epic = new Epic(_ => Granted("access-" + Guid.NewGuid().ToString("N"), "new-refresh"));

        var results = await Connector(store)
            .SyncAllAsync(new HttpClient(epic), "client-1", "secret-1", default);

        var r = Assert.Single(results);
        Assert.True(r.Succeeded, r.Message);
        Assert.Equal("new-refresh", store.Values[conn.RefreshTokenSecretId]);
        var sent = Assert.Single(epic.TokenRequests);
        Assert.Equal("refresh_token", sent["grant_type"]);
        Assert.Equal("old-refresh", sent["refresh_token"]);
        Assert.Equal("client-1", sent["client_id"]);
        Assert.Equal("secret-1", sent["client_secret"]);
        var row = await Reload(conn.Id);
        Assert.Equal(HealthConnection.Active, row.Status);
        Assert.NotNull(row.LastSyncedAt);
        Assert.Null(row.LastError);
        await using var db = fx.Health();
        Assert.True(
            await db.Resources.AnyAsync(x =>
                x.SubjectId == person && x.ResourceType == "MedicationRequest"
            )
        );
    }

    /// <summary>Refresh reuses the stored public client id without reading or sending a secret.</summary>
    [DbFact]
    public async Task A_public_connection_refresh_reuses_its_saved_client_id_without_reading_or_sending_a_secret()
    {
        await Reset();
        var store = new MemoryStore();
        var (conn, _) = await Connection(
            store,
            "synthetic-refresh-token",
            clientId: "synthetic-saved-client-id",
            publicClient: true
        );
        var epic = new Epic(_ => Granted("synthetic-access-token", "synthetic-next-refresh"));
        var secretReads = 0;

        var result = Assert.Single(
            await Connector(store)
                .SyncAllAsync(
                    new HttpClient(epic),
                    "synthetic-default-client-id",
                    "synthetic-default-secret",
                    default,
                    (_, _) =>
                    {
                        secretReads++;
                        return Task.FromResult<string?>("must-not-be-used");
                    }
                )
        );

        Assert.True(result.Succeeded, result.Message);
        Assert.Equal("synthetic-next-refresh", store.Values[conn.RefreshTokenSecretId]);
        var sent = Assert.Single(epic.TokenRequests);
        Assert.Equal("synthetic-saved-client-id", sent["client_id"]);
        Assert.DoesNotContain("client_secret", sent.Keys);
        Assert.Equal(0, secretReads);
        var saved = await Reload(conn.Id);
        Assert.Equal("synthetic-saved-client-id", saved.ClientId);
        Assert.True(saved.PublicClient);
    }

    [DbFact]
    public async Task A_token_epic_no_longer_accepts_marks_the_connection_for_a_new_sign_in_and_it_is_skipped_afterwards()
    {
        await Reset();
        var store = new MemoryStore();
        var (conn, _) = await Connection(store, "dead");
        var epic = new Epic(_ => Json("{\"error\":\"invalid_grant\"}", HttpStatusCode.BadRequest));
        var connector = Connector(store);

        var first = Assert.Single(
            await connector.SyncAllAsync(new HttpClient(epic), "c", null, default)
        );
        Assert.False(first.Succeeded);
        Assert.Contains("--health-connect", first.Message);
        Assert.Contains("start_health_connection", first.Message);
        Assert.Contains("invalid_grant", first.Message);
        Assert.Contains("Sign in to the portal again", first.Message);
        var row = await Reload(conn.Id);
        Assert.Equal(HealthConnection.NeedsReconnect, row.Status);
        Assert.Contains("invalid_grant", row.LastError);
        Assert.Equal("dead", store.Values[conn.RefreshTokenSecretId]);

        Assert.Empty(await connector.SyncAllAsync(new HttpClient(epic), "c", null, default));
        Assert.Single(epic.TokenRequests);
    }

    [DbFact]
    public async Task A_temporary_failure_keeps_the_connection_active_and_the_token_unchanged()
    {
        await Reset();
        var store = new MemoryStore();
        var (conn, _) = await Connection(store, "keep");
        var epic = new Epic(_ =>
            Json("{\"error\":\"server_error\"}", HttpStatusCode.InternalServerError)
        );

        var r = Assert.Single(
            await Connector(store).SyncAllAsync(new HttpClient(epic), "c", null, default)
        );

        Assert.False(r.Succeeded);
        var row = await Reload(conn.Id);
        Assert.Equal(HealthConnection.Active, row.Status);
        Assert.Contains("500", row.LastError);
        Assert.Null(row.LastSyncedAt);
        Assert.Equal("keep", store.Values[conn.RefreshTokenSecretId]);
    }

    [DbFact]
    public async Task A_new_token_that_cannot_be_saved_means_signing_in_again_and_nothing_is_fetched()
    {
        await Reset();
        var store = new MemoryStore();
        var (conn, person) = await Connection(store, "old");
        store.FailWrites = true;
        var epic = new Epic(_ => Granted("x-" + Guid.NewGuid().ToString("N"), "new"));

        var r = Assert.Single(
            await Connector(store).SyncAllAsync(new HttpClient(epic), "c", null, default)
        );

        Assert.False(r.Succeeded);
        var row = await Reload(conn.Id);
        Assert.Equal(HealthConnection.NeedsReconnect, row.Status);
        AssertNoSecretsDetail(row.LastError);
        AssertNoSecretsDetail(r.Message);
        await using var db = fx.Health();
        Assert.False(await db.Resources.AnyAsync(x => x.SubjectId == person));
    }

    [DbFact]
    public async Task One_connection_failing_does_not_stop_the_others()
    {
        await Reset();
        var store = new MemoryStore();
        var (bad, _) = await Connection(store, "bad");
        await Task.Delay(20); // connections run oldest first
        var (good, _) = await Connection(store, "good");
        var epic = new Epic(form =>
            form["refresh_token"] == "bad"
                ? Json("{\"error\":\"invalid_grant\"}", HttpStatusCode.BadRequest)
                : Granted("good-" + Guid.NewGuid().ToString("N"), "good-2")
        );

        var results = await Connector(store).SyncAllAsync(new HttpClient(epic), "c", null, default);

        Assert.Equal([false, true], results.Select(r => r.Succeeded));
        Assert.Equal(HealthConnection.NeedsReconnect, (await Reload(bad.Id)).Status);
        Assert.Equal("good-2", store.Values[good.RefreshTokenSecretId]);
    }

    [DbFact]
    public async Task A_response_with_no_new_refresh_token_keeps_the_saved_one()
    {
        await Reset();
        var store = new MemoryStore();
        var (conn, _) = await Connection(store, "same");
        var epic = new Epic(_ => Granted("n-" + Guid.NewGuid().ToString("N"), null));

        Assert.True(
            Assert
                .Single(
                    await Connector(store).SyncAllAsync(new HttpClient(epic), "c", null, default)
                )
                .Succeeded
        );
        Assert.Equal("same", store.Values[conn.RefreshTokenSecretId]);
    }

    [DbFact]
    public async Task A_timeout_fails_only_that_connection_and_the_others_still_sync()
    {
        await Reset();
        var store = new MemoryStore();
        var (slow, _) = await Connection(store, "slow");
        await Task.Delay(20);
        var (fine, _) = await Connection(store, "fine");
        var epic = new Epic(form =>
            form["refresh_token"] == "slow"
                ? throw new TaskCanceledException("timed out")
                : Granted("t-" + Guid.NewGuid().ToString("N"), "fine-2")
        );

        var results = await Connector(store).SyncAllAsync(new HttpClient(epic), "c", null, default);

        Assert.Equal([false, true], results.Select(r => r.Succeeded));
        var row = await Reload(slow.Id);
        Assert.Equal(HealthConnection.Active, row.Status);
        Assert.False(string.IsNullOrEmpty(row.LastError));
        Assert.Equal("fine-2", store.Values[fine.RefreshTokenSecretId]);
    }

    [DbFact]
    public async Task A_caller_cancellation_still_stops_the_sync()
    {
        await Reset();
        var store = new MemoryStore();
        await Connection(store, "any");
        using var cts = new CancellationTokenSource();
        var epic = new Epic(_ =>
        {
            cts.Cancel();
            throw new TaskCanceledException();
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Connector(store).SyncAllAsync(new HttpClient(epic), "c", null, cts.Token)
        );
    }

    [DbFact]
    public async Task A_refresh_where_every_search_fails_is_a_failure_that_imports_nothing()
    {
        await Reset();
        var store = new MemoryStore();
        var (conn, person) = await Connection(store, "r");
        var epic = new Epic(
            _ => Granted("a-" + Guid.NewGuid().ToString("N"), "r2"),
            u =>
                u.AbsolutePath.Contains("/api/FHIR/R4/")
                && !u.AbsolutePath.EndsWith("smart-configuration")
                    ? Json("{}", HttpStatusCode.ServiceUnavailable)
                    : null
        );

        var r = Assert.Single(
            await Connector(store).SyncAllAsync(new HttpClient(epic), "c", null, default)
        );

        Assert.False(r.Succeeded);
        Assert.Contains("Nothing could be read", r.Message);
        var row = await Reload(conn.Id);
        Assert.Null(row.LastSyncedAt);
        Assert.Contains("Nothing could be read", row.LastError);
        Assert.Equal("r2", store.Values[conn.RefreshTokenSecretId]); // the rotated token is kept even so
        await using var db = fx.Health();
        Assert.False(await db.Resources.AnyAsync(x => x.SubjectId == person));
    }

    [DbFact]
    public async Task A_refresh_where_some_searches_fail_imports_and_records_the_gaps()
    {
        await Reset();
        var store = new MemoryStore();
        var (conn, person) = await Connection(store, "p");
        var epic = new Epic(
            _ => Granted("a-" + Guid.NewGuid().ToString("N"), "p2"),
            u =>
                u.AbsolutePath.EndsWith("/Immunization")
                    ? Json("{}", HttpStatusCode.Forbidden)
                    : null
        );

        var r = Assert.Single(
            await Connector(store).SyncAllAsync(new HttpClient(epic), "c", null, default)
        );

        Assert.True(r.Succeeded, r.Message);
        var row = await Reload(conn.Id);
        Assert.NotNull(row.LastSyncedAt);
        Assert.StartsWith("Partial sync:", row.LastError);
        Assert.Contains("Immunization", row.LastError);
        await using var db = fx.Health();
        Assert.True(
            await db.Resources.AnyAsync(x =>
                x.SubjectId == person && x.ResourceType == "MedicationRequest"
            )
        );
    }

    private static bool IsFhirSearch(Uri u) =>
        u.AbsolutePath.Contains("/api/FHIR/R4/") && !u.AbsolutePath.EndsWith("smart-configuration");

    [DbFact]
    public async Task Forbidden_list_searches_do_not_make_a_fetch_that_read_everything_else_a_failure()
    {
        await Reset();
        var store = new MemoryStore();
        var (conn, person) = await Connection(store, "l");
        // Every permitted search succeeds with nothing in it; only the optional List search is forbidden.
        var epic = new Epic(
            _ => Granted("a-" + Guid.NewGuid().ToString("N"), "l2"),
            u =>
                u.AbsolutePath.EndsWith("/List") ? Json("{}", HttpStatusCode.Forbidden)
                : IsFhirSearch(u) ? Json("{\"resourceType\":\"Bundle\",\"entry\":[]}")
                : null
        );

        var r = Assert.Single(
            await Connector(store).SyncAllAsync(new HttpClient(epic), "c", null, default)
        );

        Assert.True(r.Succeeded, r.Message);
        Assert.NotNull((await Reload(conn.Id)).LastSyncedAt);
        await using var db = fx.Health();
        Assert.True(
            await db.Resources.AnyAsync(x => x.SubjectId == person && x.ResourceType == "List"),
            "the empty current lists are imported"
        );
    }

    private static SmartFhirSync.SmartTokens Tokens(string access, string? refresh) =>
        new(access, refresh, "pat1", JsonDocument.Parse("{}").RootElement.Clone());

    private async Task<(Guid Person, Provider Provider)> PersonAndProvider()
    {
        var person = fx.NewPerson();
        await using var db = fx.Health();
        var provider = new Provider
        {
            Name = "Epic-" + Guid.NewGuid().ToString("N")[..8],
            DefaultSensitivity = Sensitivity.Standard,
        };
        db.Providers.Add(provider);
        await db.SaveChangesAsync();
        return (person.Id, provider);
    }

    [DbFact]
    public async Task Connecting_saves_the_connection_and_token_even_when_the_first_fetch_wholly_fails_and_does_not_mark_it_synced()
    {
        await Reset();
        var store = new MemoryStore();
        var (person, provider) = await PersonAndProvider();
        var epic = new Epic(
            _ => Granted("x", "y"),
            u => IsFhirSearch(u) ? Json("{}", HttpStatusCode.ServiceUnavailable) : null
        );

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Connector(store)
                .CompleteConnectionAsync(
                    new HttpClient(epic),
                    Base,
                    Tokens("a", "first-refresh"),
                    person,
                    provider,
                    default
                )
        );

        Assert.Contains("Nothing could be read", ex.Message);
        await using var check = fx.Health();
        var row = await check
            .HealthConnections.AsNoTracking()
            .SingleAsync(c => c.SubjectId == person);
        Assert.Equal(HealthConnection.Active, row.Status);
        Assert.Null(row.LastSyncedAt);
        Assert.Contains("Nothing could be read", row.LastError);
        Assert.Equal("first-refresh", store.Values[row.RefreshTokenSecretId]);
    }

    [DbFact]
    public async Task Connecting_with_a_good_fetch_marks_it_synced_and_a_response_with_no_refresh_token_is_refused()
    {
        await Reset();
        var store = new MemoryStore();
        var (person, provider) = await PersonAndProvider();
        var epic = new Epic(_ => Granted("x", "y"));
        var connector = Connector(store);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            connector.CompleteConnectionAsync(
                new HttpClient(epic),
                Base,
                Tokens("a", null),
                person,
                provider,
                default
            )
        );

        var summary = await connector.CompleteConnectionAsync(
            new HttpClient(epic),
            Base,
            Tokens("tok-" + Guid.NewGuid().ToString("N"), "r1"),
            person,
            provider,
            default
        );
        Assert.True(summary.Added > 0);
        await using var check = fx.Health();
        var row = await check
            .HealthConnections.AsNoTracking()
            .SingleAsync(c => c.SubjectId == person);
        Assert.NotNull(row.LastSyncedAt);
        Assert.Null(row.LastError);
    }

    [DbFact]
    public async Task Each_connection_uses_its_own_client_secret_and_the_rest_use_the_default()
    {
        await Reset();
        var store = new MemoryStore();
        await Connection(store, "r-own", "secret-id-a");
        await Connection(store, "r-default");
        var epic = new Epic(form =>
            Granted("a-" + Guid.NewGuid().ToString("N"), "n-" + form["refresh_token"])
        );

        var results = await Connector(store)
            .SyncAllAsync(new HttpClient(epic), "c", null, default, (id, _) =>
                Task.FromResult<string?>(id is null ? "default-secret" : "own-" + id)
            );

        Assert.All(results, r => Assert.True(r.Succeeded, r.Message));
        Assert.Equal(
            "own-secret-id-a",
            epic.TokenRequests.Single(t => t["refresh_token"] == "r-own")["client_secret"]
        );
        Assert.Equal(
            "default-secret",
            epic.TokenRequests.Single(t => t["refresh_token"] == "r-default")["client_secret"]
        );
    }

    [DbFact]
    public async Task A_client_secret_that_cannot_be_read_fails_only_that_connection_and_keeps_it_active()
    {
        await Reset();
        var store = new MemoryStore();
        var (broken, _) = await Connection(store, "r-broken", "secret-id-x");
        await Connection(store, "r-fine");
        var epic = new Epic(_ => Granted("a-" + Guid.NewGuid().ToString("N"), "next"));

        var results = await Connector(store)
            .SyncAllAsync(new HttpClient(epic), "c", null, default, (id, _) =>
                id is null
                    ? Task.FromResult<string?>("default")
                    : throw new InvalidOperationException(@"bws stderr at C:\synthetic\host\path")
            );

        Assert.Single(results, r => r.Succeeded);
        var failed = Assert.Single(results, r => !r.Succeeded);
        AssertNoSecretsDetail(failed.Message);
        var row = await Reload(broken.Id);
        Assert.Equal(HealthConnection.Active, row.Status);
        AssertNoSecretsDetail(row.LastError);
        Assert.Single(epic.TokenRequests); // the unreadable one never reached Epic, and its saved token was not spent
        Assert.Equal("r-broken", store.Values[broken.RefreshTokenSecretId]);
    }

    [DbFact]
    public async Task Connecting_records_the_client_secret_id_for_later_refreshes()
    {
        await Reset();
        var store = new MemoryStore();
        var (person, provider) = await PersonAndProvider();
        var epic = new Epic(_ => Granted("x", "y"));

        await Connector(store)
            .CompleteConnectionAsync(
                new HttpClient(epic),
                Base,
                Tokens("tok-" + Guid.NewGuid().ToString("N"), "r1"),
                person,
                provider,
                default,
                "secret-id-z"
            );

        await using var check = fx.Health();
        Assert.Equal(
            "secret-id-z",
            (
                await check.HealthConnections.AsNoTracking().SingleAsync(c => c.SubjectId == person)
            ).ClientSecretId
        );
    }

    [DbFact]
    public async Task Reconnecting_without_a_secret_id_goes_back_to_the_default_secret()
    {
        await Reset();
        var store = new MemoryStore();
        var (conn, person) = await Connection(store, "r-old", "secret-id-own");
        Provider provider;
        await using (var db = fx.Health())
            provider = await db.Providers.AsNoTracking().FirstAsync(p => p.Id == conn.ProviderId);
        var epic = new Epic(_ => Granted("x", "y"));

        await Connector(store)
            .CompleteConnectionAsync(
                new HttpClient(epic),
                Base,
                Tokens("tok-" + Guid.NewGuid().ToString("N"), "r-new"),
                person,
                provider,
                default
            );

        Assert.Null((await Reload(conn.Id)).ClientSecretId);
    }

    [DbFact]
    public async Task An_unreadable_default_secret_does_not_stop_connections_that_have_their_own()
    {
        await Reset();
        var store = new MemoryStore();
        await Connection(store, "r-own", "secret-id-own");
        await Connection(store, "r-default");
        var epic = new Epic(_ => Granted("a-" + Guid.NewGuid().ToString("N"), "next"));

        var results = await Connector(store)
            .SyncAllAsync(new HttpClient(epic), "c", null, default, (id, _) =>
                id is null
                    ? throw new InvalidOperationException(@"bws stderr at C:\synthetic\host\path")
                    : Task.FromResult<string?>("own")
            );

        Assert.Single(results, r => r.Succeeded);
        AssertNoSecretsDetail(Assert.Single(results, r => !r.Succeeded).Message);
    }

    // Never thrown by test code, so it reads as the runtime's own failure.
    private sealed class Unreachable(Exception failure) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromException<HttpResponseMessage>(failure);
    }

    /// <summary>An unreachable or silent health system is reported as such, not as a server fault.</summary>
    /// <param name="timesOut">Whether the request times out instead of failing to connect.</param>
    /// <param name="expected">What the caller is told.</param>
    [DbTheory]
    [InlineData(false, "could not be reached (ConnectionError)")]
    [InlineData(true, "did not answer in time")]
    public async Task An_unreachable_health_system_is_named_as_the_cause(bool timesOut, string expected)
    {
        await Reset();
        var store = new MemoryStore();
        var (conn, _) = await Connection(store, "keep");
        var server = new Unreachable(timesOut
            ? new TaskCanceledException("synthetic-runtime-text")
            : new HttpRequestException(HttpRequestError.ConnectionError, "synthetic-runtime-text"));

        var result = Assert.Single(
            await Connector(store).SyncAllAsync(new HttpClient(server), "c", null, default)
        );

        var row = await Reload(conn.Id);
        foreach (var text in new[] { result.Message, row.LastError! })
        {
            Assert.Contains(expected, text);
            Assert.Contains("under reference", text);
            Assert.DoesNotContain("unexpected server error", text);
            Assert.DoesNotContain("synthetic-runtime-text", text);
        }
    }

    /// <summary>A reply that is not JSON is reported as the health system's, not as a server fault or a network one.</summary>
    [DbFact]
    public async Task An_unreadable_reply_is_named_as_the_cause()
    {
        await Reset();
        var store = new MemoryStore();
        var (conn, _) = await Connection(store, "keep");

        var result = Assert.Single(
            await Connector(store).SyncAllAsync(new HttpClient(new MaintenancePage()), "c", null, default)
        );

        var row = await Reload(conn.Id);
        foreach (var text in new[] { result.Message, row.LastError! })
        {
            Assert.Contains("sent a reply that could not be read", text);
            Assert.Contains("under reference", text);
            Assert.DoesNotContain("unexpected server error", text);
            Assert.DoesNotContain("internet connection", text);
            Assert.DoesNotContain("synthetic-page-text", text);
        }
    }

    private sealed class MaintenancePage : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>synthetic-page-text</html>") });
    }

    /// <summary>The result and the saved status describe a runtime file error the same caller-facing way tools do.</summary>
    [DbFact]
    public async Task A_file_error_during_a_sync_is_reported_by_type_and_reference()
    {
        await Reset();
        var store = new MemoryStore();
        var (conn, _) = await Connection(store, "keep");
        var root = Directory.CreateTempSubdirectory("synthetic-sync-root-");
        try
        {
            // A file where the staging folder belongs makes the runtime throw an IOException.
            await File.WriteAllTextAsync(Path.Combine(root.FullName, "Pending"), "");
            var connector = new HealthSystemConnector(
                fx.Get<IDbContextFactory<HealthDbContext>>(),
                new HealthImporter(
                    fx.Get<IDbContextFactory<HealthDbContext>>(),
                    fx.Get<IDbContextFactory<CoreDbContext>>(),
                    root.FullName
                ),
                store
            );

            var result = Assert.Single(
                await connector.SyncAllAsync(new HttpClient(new Epic(_ => Granted("x", "keep"))), "c", null, default)
            );

            Assert.False(result.Succeeded);
            var row = await Reload(conn.Id);
            foreach (var text in new[] { result.Message, row.LastError! })
            {
                Assert.DoesNotContain(root.Name, text);
                Assert.Contains("IOException", text);
                Assert.Contains("under reference", text);
            }
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
