using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using Sailfold.Data;
using Sailfold.Gateway;
using Sailfold.Gateway.Admin;
using Sailfold.Lens.Finance;
using Sailfold.Lens.Finance.Models;
using Sailfold.Lens.Health.Tools;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Sailfold.Tests;

/// <summary>The admin explorer's gates (ADR-0006): settings, listener, administrator list and redaction rules.</summary>
public sealed class AdminExplorerGateTests
{
    private const string AlexLogin = "https://idp.test/|google-oauth2|alex";

    internal static int FreePort()
    {
        using var socket = new TcpListener(System.Net.IPAddress.Loopback, 0);
        socket.Start();
        return ((System.Net.IPEndPoint)socket.LocalEndpoint).Port;
    }

    internal static Action<GatewayOptions> WithAdmin(string login = AlexLogin) =>
        o =>
        {
            o.Admin.ListenUrl = $"http://127.0.0.1:{FreePort()}";
            o.Admin.PublicUrl = "https://sailfold.example.ts.net:8443";
            o.Admin.Users = [login];
        };

    private static Task<WebAppTests.Host> StartAsync() =>
        WebAppTests.Host.StartAsync(
            configure: WithAdmin(),
            services: s =>
            {
                // No database: the gates under test answer before any query.
                s.AddDbContextFactory<CoreDbContext>(o => o.UseNpgsql("Host=127.0.0.1;Port=1;Database=none;Username=none;Timeout=1"));
                s.AddSingleton<AdminExplorer>();
            }
        );

    /// <summary>The explorer does not exist on the listener Funnel maps, signed in or not.</summary>
    [Fact]
    public async Task The_public_listener_has_no_admin_endpoints()
    {
        await using var host = await StartAsync();
        var csrf = await host.SignIn("google-oauth2|alex");
        foreach (var path in new[] { "/web/admin/tables", "/web/admin/status", "/WEB/ADMIN/tables", "/api/v1/web/admin/tables", "/API/V1/Web/Admin/status" })
            Assert.Equal(HttpStatusCode.NotFound, (await host.Send(HttpMethod.Get, path, csrf)).StatusCode);
        foreach (var path in new[] { "/web/admin/rows", "/api/v1/web/admin/rows" })
            Assert.Equal(HttpStatusCode.NotFound, (await host.Send(HttpMethod.Post, path, csrf)).StatusCode);
    }

    /// <summary>A Funnel request is refused on the admin listener, and that listener serves nothing but the web app.</summary>
    [Fact]
    public async Task The_admin_listener_refuses_funnel_requests_and_other_routes()
    {
        await using var host = await StartAsync();
        var csrf = await host.SignIn("google-oauth2|alex");
        foreach (var path in new[] { "/", "/dashboard/admin", "/web/session", "/api/v1/web/admin/tables" })
            Assert.Equal(
                HttpStatusCode.NotFound,
                (await host.Admin(HttpMethod.Get, path, csrf, null, (AdminWeb.FunnelHeader, "?1"))).StatusCode
            );
        foreach (var path in new[] { "/mcp", "/web/signin", "/mobile/recordings" })
            Assert.Equal(HttpStatusCode.NotFound, (await host.Admin(HttpMethod.Post, path, csrf)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Admin(HttpMethod.Get, "/dashboard/admin")).StatusCode);
    }

    /// <summary>Signed out and non-administrator callers get nothing from any endpoint.</summary>
    [Fact]
    public async Task Only_a_signed_in_administrator_is_let_in()
    {
        await using var host = await StartAsync();
        var signedOut = await host.Admin(HttpMethod.Get, "/web/session");
        Assert.Equal(
            "https://sailfold.example.ts.net",
            (await signedOut.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("signInAt").GetString()
        );
        foreach (var path in new[] { "/api/v1/web/admin/tables", "/api/v1/web/admin/status" })
            Assert.Equal(HttpStatusCode.Unauthorized, (await host.Admin(HttpMethod.Get, path)).StatusCode);

        var csrf = await host.SignIn("google-oauth2|sam");
        // The page on the admin address needs to know where it is, administrator or not, so it does not try /mcp there.
        var onAdmin = await host.Admin(HttpMethod.Get, "/web/session");
        Assert.True((await onAdmin.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("adminSite").GetBoolean());
        Assert.False((await host.Session()).GetProperty("adminSite").GetBoolean());
        Assert.Equal(JsonValueKind.Null, (await host.Session()).GetProperty("admin").ValueKind);
        foreach (var path in new[] { "/api/v1/web/admin/tables", "/api/v1/web/admin/status" })
        {
            // Refused either way: 403, or 500 when the refusal cannot be written to the access log. Never data.
            var refused = await host.Admin(HttpMethod.Get, path, csrf);
            Assert.False(refused.IsSuccessStatusCode);
            Assert.DoesNotContain("tables\":", await refused.Content.ReadAsStringAsync());
        }
    }

    /// <summary>An administrator's read needs the CSRF token, and answers nothing when the database or log is unavailable.</summary>
    [Fact]
    public async Task An_unreadable_database_shows_nothing_and_names_a_reference()
    {
        await using var host = await StartAsync();
        var csrf = await host.SignIn("google-oauth2|alex");
        Assert.EndsWith(":8443/dashboard/admin", (await host.Session()).GetProperty("admin").GetProperty("url").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Admin(HttpMethod.Get, "/api/v1/web/admin/tables")).StatusCode);
        var failed = await host.Admin(HttpMethod.Get, "/api/v1/web/admin/tables", csrf);
        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        Assert.Contains("reference", await failed.Content.ReadAsStringAsync());
        Assert.Equal("no-store", failed.Headers.CacheControl!.ToString());
    }

    /// <summary>Every endpoint under <c>/web/admin</c>, taken from what <see cref="AdminWeb">AdminWeb</see> really maps.</summary>
    internal static List<(HttpMethod Method, string Path)> AdminEndpoints(WebAppTests.Host host)
    {
        var endpoints = host.Endpoints
            .Where(e => e.RoutePattern.RawText!.StartsWith(ApiRoutes.Prefix + "/web/admin", StringComparison.Ordinal))
            .SelectMany(e => e.Metadata.GetRequiredMetadata<HttpMethodMetadata>().HttpMethods.Select(m => (new HttpMethod(m), e.RoutePattern.RawText!)))
            .ToList();
        // Exactly four endpoints are exposed, all under the versioned API.
        Assert.Equal(4, endpoints.Count);
        Assert.All(endpoints, endpoint => Assert.True(endpoint.Item2.StartsWith(ApiRoutes.Prefix + "/web/admin", StringComparison.Ordinal)));
        return endpoints;
    }

    /// <summary>
    /// An administrator's session that sat idle too long, or passed its absolute limit, is refused by every admin endpoint,
    /// with the CSRF token it was issued and the same cookie.
    /// </summary>
    [Fact]
    public async Task An_expired_administrator_session_is_refused_on_every_admin_endpoint()
    {
        await using var host = await StartAsync();
        var endpoints = AdminEndpoints(host);
        var cookies = new Dictionary<string, string>();
        async Task<List<(string Path, HttpStatusCode Status)>> CallAll(string csrf)
        {
            var answers = new List<(string, HttpStatusCode)>();
            foreach (var (method, path) in endpoints)
            {
                foreach (var (name, value) in cookies)
                    host.Cookies[name] = value;
                var response = await host.Admin(method, path, csrf, method == HttpMethod.Get ? null : new { });
                answers.Add((path, response.StatusCode));
            }
            return answers;
        }
        async Task<string> SignIn()
        {
            var csrf = await host.SignIn("google-oauth2|alex");
            cookies = new(host.Cookies);
            // Accepted while fresh: without a database the answer is a failure, but not a refusal of the sign-in.
            Assert.All(await CallAll(csrf), a => Assert.NotEqual(HttpStatusCode.Unauthorized, a.Status));
            return csrf;
        }

        var idle = await SignIn();
        host.Clock.Advance(TimeSpan.FromMinutes(31));
        Assert.All(await CallAll(idle), a => Assert.Equal((a.Path, HttpStatusCode.Unauthorized), a));

        var busy = await SignIn();
        for (var minutes = 25; minutes < 8 * 60; minutes += 25)
        {
            host.Clock.Advance(TimeSpan.FromMinutes(25));
            Assert.Equal(HttpStatusCode.OK, (await host.Send(HttpMethod.Post, "/mcp", busy)).StatusCode);
        }
        host.Clock.Advance(TimeSpan.FromMinutes(25));
        Assert.All(await CallAll(busy), a => Assert.Equal((a.Path, HttpStatusCode.Unauthorized), a));
    }

    /// <summary>Each unsafe setting stops the Gateway and names the setting.</summary>
    [Theory]
    [InlineData("http://0.0.0.0:5181", "https://ge.example.ts.net:8443", AlexLogin, "Gateway:Admin:ListenUrl")]
    [InlineData("http://127.0.0.1:5180", "https://ge.example.ts.net:8443", AlexLogin, "port 5180")]
    [InlineData("http://127.0.0.1:5181", "https://ge.example.ts.net", AlexLogin, "Gateway:Admin:PublicUrl")]
    [InlineData("http://127.0.0.1:5181", "https://other.example.ts.net:8443", AlexLogin, "Gateway:Admin:PublicUrl")]
    [InlineData("http://127.0.0.1:5181", "https://ge.example.ts.net:8443", "https://idp.test/|google-oauth2|stranger", "not the Subject")]
    [InlineData(null, null, AlexLogin, "no ListenUrl")]
    public void Unsafe_settings_are_refused(string? listen, string? address, string admin, string named)
    {
        var options = new GatewayOptions
        {
            PublicUrl = "https://ge.example.ts.net",
            Authority = "https://idp.test/",
            Users = [new() { Subject = AlexLogin, Name = "Alex", Access = "write" }],
            Admin = new() { ListenUrl = listen, PublicUrl = address, Users = [admin] },
        };
        var error = Assert.Throws<InvalidOperationException>(() => options.Validate(isDevelopment: false));
        Assert.Contains(named, error.Message);
    }

    /// <summary>Credentials are removed from text and JSON, wherever they sit.</summary>
    [Fact]
    public void Credential_looking_values_are_scrubbed()
    {
        const string jwt = "eyJhbGciOiJSUzI1NiJ9.eyJzdWIiOiJzeW50aGV0aWMifQ.c2lnbmF0dXJl";
        var json = AdminColumnPolicy.ScrubJson(
            $$$"""{"access_token":"synthetic-a","note":"token {{{jwt}}}","list":[{"name":"refresh_token","valueString":"synthetic-b"}],"url":"https://x.test/a?access_token=synthetic-c&ok=1","size":2}"""
        );
        foreach (var secret in new[] { "synthetic-a", "synthetic-b", "synthetic-c", jwt })
            Assert.DoesNotContain(secret, json);
        Assert.Contains("\"size\":2", json);
        Assert.Contains("ok=1", json);
        Assert.DoesNotContain("synthetic-plaid", AdminColumnPolicy.ScrubText("access-sandbox-0000aaaa-1111-2222-3333-444455556666 synthetic"));
        Assert.Contains(AdminColumnPolicy.Redacted, AdminColumnPolicy.ScrubJson("{not json"));
    }

    /// <summary>Whatever the scrubber would change is something the explorer will not match on.</summary>
    [Theory]
    [InlineData("eyJhbGciOiJSUzI1NiJ9.eyJzdWIiOiJzeW50aGV0aWMifQ.c2lnbmF0dXJl")]
    [InlineData("Bearer synthetic-bearer-value-0000")]
    [InlineData("access-sandbox-0000aaaa-1111-2222-3333-444455556666")]
    [InlineData("-----BEGIN PRIVATE KEY-----\nsynthetic")]
    [InlineData("https://x.test/a?ACCESS_TOKEN=synthetic-c")]
    [InlineData("https://x.test/a#authSig=synthetic")]
    public void Every_scrubbed_value_is_left_out_of_matching(string value)
    {
        Assert.NotEqual(value, AdminColumnPolicy.ScrubText(value));
        Assert.Matches(new Regex(AdminColumnPolicy.SecretHint, RegexOptions.IgnoreCase), value);
    }

    /// <summary>A column whose name suggests a credential may be shown only if it is named here with the reason it is not one.</summary>
    [Fact]
    public void No_visible_column_has_a_credential_name()
    {
        // A host name the connection trusts for sign-in, not a credential.
        string[] reviewed = ["health.connection.trusted_authorization_host"];
        var suspicious = AdminColumnPolicy.Classified
            .Where(c => c.Value && !reviewed.Contains(c.Key) && AdminColumnPolicy.LooksSecretName(c.Key.Split('.')[2]))
            .Select(c => c.Key);
        Assert.Empty(suspicious);
        Assert.False(AdminColumnPolicy.IsVisible("pets.care_share", "credential_hash"));
        Assert.False(AdminColumnPolicy.IsVisible("pets.care_share", "SomeNewColumn"));
    }

    /// <summary>Pending approval details can contain private goal, commitment or watch list values.</summary>
    [Fact]
    public void Pending_action_review_details_are_hidden()
    {
        Assert.False(AdminColumnPolicy.Classified["mobile.confirmed_action_proposal.review_payload"]);
    }
}

/// <summary>The explorer against a real database, with synthetic records.</summary>
public sealed class AdminExplorerDatabaseTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private readonly EphemeralDataProtectionProvider protection = new();

    private AdminExplorer Explorer() => new(fx.Get<IDbContextFactory<CoreDbContext>>(), protection);

    private static JsonElement Json(object answer) => JsonSerializer.SerializeToElement(answer);

    /// <summary>Every column in the household schemas is classified, so a migration cannot add one nobody has looked at.</summary>
    [DbFact]
    public async Task Every_column_is_classified_as_visible_or_secret()
    {
        await using var connection = new NpgsqlConnection(fx.ConnectionString);
        await connection.OpenAsync();
        var columns = new List<string>();
        await AdminCatalog.ReadAsync(
            connection,
            "SELECT table_schema || '.' || table_name || '.' || column_name FROM information_schema.columns "
                + "WHERE table_schema = ANY(@schemas) AND table_name <> '__ef_migrations_history'",
            r => columns.Add(r.GetString(0)),
            default
        );
        var missing = columns.Where(c => !AdminColumnPolicy.Classified.ContainsKey(c)).Order().ToList();
        var stale = AdminColumnPolicy.Classified.Keys.Except(columns).Order().ToList();
        Assert.True(
            missing.Count == 0 && stale.Count == 0,
            $"Update Sailfold.Gateway/Admin/AdminColumns.txt. Add, with ! for a secret: {string.Join(", ", missing)}. Remove: {string.Join(", ", stale)}."
        );
    }

    /// <summary>A stored secret is never returned, and cannot be found by searching, filtering or sorting.</summary>
    [DbFact]
    public async Task Stored_secrets_are_never_returned_or_probed()
    {
        var (person, login, _) = fx.NewPerson("Owner");
        var secret = "synthetic-secret-" + Guid.NewGuid().ToString("N");
        await using (var core = fx.Core())
        {
            core.ConnectedMailboxes.Add(new ConnectedMailbox { OwnerPersonId = person, Alias = "box-" + person.ToString("N")[..8], TokenSecretId = secret });
            await core.SaveChangesAsync();
        }
        using var caller = DbFixture.As(login);

        var rows = Json(await Explorer().PageAsync(new("mail.mailbox", Full: true, Filters: [new("owner_person_id", "eq", person.ToString())]), login, default));
        Assert.Equal(1, rows.GetProperty("total").GetInt64());
        Assert.DoesNotContain(secret, rows.GetRawText());
        Assert.Contains("token_secret_id", rows.GetProperty("hidden").EnumerateArray().Select(h => h.GetString()));

        Assert.Equal(0, Json(await Explorer().PageAsync(new("mail.mailbox", Search: secret), login, default)).GetProperty("total").GetInt64());
        foreach (var request in new AdminRowsQuery[]
        {
            new("mail.mailbox", Sort: "token_secret_id"),
            new("mail.mailbox", Filters: [new("token_secret_id", "contains", "synthetic")]),
        })
            await Assert.ThrowsAsync<AdminRequestException>(() => Explorer().PageAsync(request, login, default));
    }

    /// <summary>Text the explorer redacts takes no part in filtering, search or sorting.</summary>
    [DbFact]
    public async Task Redacted_text_takes_no_part_in_matching_or_sorting()
    {
        var (person, login, _) = fx.NewPerson("Owner");
        var tail = Guid.NewGuid().ToString("N")[..8];
        await using (var core = fx.Core())
        {
            core.ConnectedMailboxes.Add(new ConnectedMailbox { OwnerPersonId = person, Alias = $"a-{tail}?token=zz{tail}", TokenSecretId = "synthetic" });
            core.ConnectedMailboxes.Add(new ConnectedMailbox { OwnerPersonId = person, Alias = $"b-{tail}", TokenSecretId = "synthetic" });
            await core.SaveChangesAsync();
        }
        using var caller = DbFixture.As(login);
        AdminFilter mine = new("owner_person_id", "eq", person.ToString());
        async Task<long> Total(AdminRowsQuery request) => Json(await Explorer().PageAsync(request, login, default)).GetProperty("total").GetInt64();

        foreach (var (op, value) in new[] { ("contains", "token=zz"), ("eq", $"a-{tail}?token=zz{tail}"), ("gt", "a"), ("lt", "b") })
            Assert.Equal(op == "gt" ? 1 : 0, await Total(new("mail.mailbox", Filters: [mine, new("alias", op, value)])));
        Assert.Equal(0, await Total(new("mail.mailbox", Search: $"zz{tail}")));
        Assert.Equal(1, await Total(new("mail.mailbox", Search: $"b-{tail}")));

        // Sorting treats the redacted value as empty, which comes last ascending, and pages still cover every row once.
        var query = new AdminRowsQuery("mail.mailbox", Limit: 1, Sort: "alias", Filters: [mine]);
        var first = Json(await Explorer().PageAsync(query, login, default));
        Assert.Equal($"b-{tail}", first.GetProperty("items")[0].GetProperty("alias").GetString());
        var second = Json(await Explorer().PageAsync(query with { Cursor = first.GetProperty("nextCursor").GetString() }, login, default));
        Assert.Contains(AdminColumnPolicy.Redacted, second.GetProperty("items")[0].GetProperty("alias").GetString());
        Assert.False(second.GetProperty("hasMore").GetBoolean());
    }

    /// <summary>Unknown names, injection attempts and out-of-range values are refused with the cause.</summary>
    [DbFact]
    public async Task Bad_requests_are_refused_and_writes_are_impossible()
    {
        var (_, login, _) = fx.NewPerson("Owner");
        using var caller = DbFixture.As(login);
        foreach (var request in new AdminRowsQuery[]
        {
            new("core.data_subject; DROP TABLE core.household"),
            new("pg_catalog.pg_authid"),
            new("core.__ef_migrations_history"),
            new("core.data_subject", Limit: 1000),
            new AdminRowsQuery("core.data_subject") { Unknown = new() { ["page"] = JsonSerializer.SerializeToElement(1) } },
            new("core.data_subject", Sort: "Id\" DESC; --"),
            new("core.data_subject", Filters: [new("id", "like", "x")]),
            new("core.data_subject", Filters: [new("id", "eq", "not-a-uuid")]),
            new("core.data_subject", Search: new string('x', 500)),
        })
        {
            var refused = await Assert.ThrowsAsync<AdminRequestException>(() => Explorer().PageAsync(request, login, default));
            Assert.NotEmpty(refused.Message);
        }
        var injected = Json(await Explorer().PageAsync(new("core.data_subject", Search: "'; DROP TABLE core.household; --"), login, default));
        Assert.Equal(0, injected.GetProperty("total").GetInt64());

        await using var db = fx.Core();
        await db.Database.OpenConnectionAsync();
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        await using var transaction = await AdminExplorer.BeginReadOnlyAsync(connection, default);
        await using var write = new NpgsqlCommand("UPDATE core.household SET name = name", connection, transaction);
        var error = await Assert.ThrowsAsync<PostgresException>(() => write.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.ReadOnlySqlTransaction, error.SqlState);
    }

    /// <summary>
    /// A read is logged against the member it shows, including through a parent row, and the member sees it in their access
    /// log whatever table it was.
    /// </summary>
    [DbFact]
    public async Task A_member_sees_that_the_administrator_read_their_records()
    {
        var admin = fx.NewPerson("Owner");
        var member = fx.NewPerson("Other");
        var mailbox = Guid.NewGuid();
        await using (var core = fx.Core())
        {
            core.ConnectedMailboxes.Add(new ConnectedMailbox { Id = mailbox, OwnerPersonId = member.Id, Alias = "m-" + member.Id.ToString("N")[..8], TokenSecretId = "synthetic" });
            await core.SaveChangesAsync();
        }
        using (DbFixture.As(admin.Login))
            await Explorer().PageAsync(new("mail.mailbox", Filters: [new("id", "eq", mailbox.ToString())]), admin.Login, default);

        await using var log = fx.Core();
        var entry = await log.AccessLog.SingleAsync(l => l.SubjectId == member.Id);
        Assert.Equal(("mail.mailbox", HouseholdAccess.AdminExplorerTool, admin.Login, 1), (entry.Domain, entry.Tool, entry.Actor, entry.Count));

        using (DbFixture.As(member.Login))
            Assert.Contains(HouseholdAccess.AdminExplorerTool, await fx.Get<HealthTools>().GetHealthAccessLog());
    }

    /// <summary>
    /// Finding a record by id and listing recorded failures also show a member's data, so both are logged against the member
    /// and appear in the member's own access log. An endpoint added to the explorer fails here until it is covered.
    /// </summary>
    [DbFact]
    public async Task Every_admin_read_of_a_members_data_is_in_their_access_log()
    {
        var admin = fx.NewPerson("Owner");
        var member = fx.NewPerson("Other");
        var item = new PlaidItem
        {
            SubjectId = member.Id,
            ItemId = "synthetic-item-" + member.Id.ToString("N"),
            AccessTokenSecretId = "synthetic",
            InstitutionName = "Synthetic Bank",
            LastError = "Synthetic failure",
            // Far ahead, so it is among the few newest failures the status view lists.
            ConnectedAt = DateTimeOffset.UtcNow.AddYears(50),
        };
        var finance = fx.Get<IDbContextFactory<FinanceDbContext>>();
        await using (var db = await finance.CreateDbContextAsync())
        {
            db.PlaidItems.Add(item);
            await db.SaveChangesAsync();
        }
        try
        {
            // What each endpoint does with the member's record. The catalog answers with structure only, so it names nobody.
            var reads = new Dictionary<string, Func<AdminExplorer, Task<object>>?>
            {
                ["/api/v1/web/admin/tables"] = null,
                ["/api/v1/web/admin/rows"] = e => e.PageAsync(new("finance.plaid_item", Filters: [new("id", "eq", item.Id.ToString())]), admin.Login, default),
                ["/api/v1/web/admin/find"] = e => e.FindAsync(item.Id.ToString(), default),
                ["/api/v1/web/admin/status"] = e => e.StatusAsync(default),
            };
            await using (var host = await WebAppTests.Host.StartAsync(
                configure: AdminExplorerGateTests.WithAdmin(),
                services: s => s.AddSingleton<AdminExplorer>()))
                Assert.Equal(
                    reads.Keys.Order(),
                    AdminExplorerGateTests.AdminEndpoints(host).Select(e => e.Path).Distinct().Order()
                );

            foreach (var (path, read) in reads)
            {
                if (read is null)
                    continue;
                await using var log = fx.Core();
                var before = await log.AccessLog.CountAsync(l => l.SubjectId == member.Id);
                using (DbFixture.As(admin.Login))
                    Assert.Contains("finance.plaid_item", Json(await read(Explorer())).GetRawText());
                var entries = await log.AccessLog.Where(l => l.SubjectId == member.Id).OrderBy(l => l.At).ToListAsync();
                Assert.True(entries.Count == before + 1, $"{path} added {entries.Count - before} access log entries for the member; expected 1.");
                Assert.Equal(("finance.plaid_item", HouseholdAccess.AdminExplorerTool, admin.Login, 1), (entries[^1].Domain, entries[^1].Tool, entries[^1].Actor, entries[^1].Count));
            }

            using (DbFixture.As(member.Login))
            {
                var seen = JsonDocument.Parse(await fx.Get<HealthTools>().GetHealthAccessLog()).RootElement;
                Assert.Equal(3, seen.EnumerateArray().Count(e => e.GetProperty("table").GetString() == "finance.plaid_item"));
            }
        }
        finally
        {
            await using var db = await finance.CreateDbContextAsync();
            db.PlaidItems.Remove(item);
            await db.SaveChangesAsync();
        }
    }

    /// <summary>
    /// Every admin endpoint, at both addresses, writes the administrator's own access log entry for the read, whether or
    /// not it shows anyone's records.
    /// </summary>
    [DbFact]
    public async Task Every_admin_endpoint_logs_the_read()
    {
        var subject = "google-oauth2|admin-" + Guid.NewGuid().ToString("N")[..8];
        var login = "https://idp.test/|" + subject;
        var person = Guid.NewGuid();
        await using (var core = fx.Core())
        {
            core.DataSubjects.Add(new DataSubject { Id = person, Kind = DataSubjectKind.Person, DisplayName = "Admin-" + subject[^8..] });
            core.PersonAccounts.Add(new PersonAccount { Login = login, PersonId = person });
            await core.SaveChangesAsync();
        }
        var withAdmin = AdminExplorerGateTests.WithAdmin(login);
        await using var host = await WebAppTests.Host.StartAsync(
            configure: o =>
            {
                o.Users.Add(new() { Subject = login, Name = "Admin", Access = "write" });
                withAdmin(o);
            },
            services: s =>
            {
                s.AddSingleton(fx.Get<IDbContextFactory<CoreDbContext>>());
                s.AddSingleton<AdminExplorer>();
            });
        var csrf = await host.SignIn(subject);
        // What each endpoint is asked, and the name its read is logged under. A new endpoint fails here until it is added.
        var reads = new Dictionary<string, (object? Body, string Domain)>
        {
            ["/api/v1/web/admin/tables"] = (null, "catalog"),
            ["/api/v1/web/admin/status"] = (null, "status"),
            ["/api/v1/web/admin/rows"] = (new { table = "core.data_subject" }, "core.data_subject"),
            ["/api/v1/web/admin/find"] = (new { id = Guid.NewGuid().ToString() }, "find"),
        };

        foreach (var (method, path) in AdminExplorerGateTests.AdminEndpoints(host))
        {
            var (body, domain) = reads[path];
            await using var log = fx.Core();
            var own = log.AccessLog.Where(l => l.Actor == login && l.SubjectId == null);
            var before = await own.CountAsync();

            var response = await host.Admin(method, path, csrf, body);

            Assert.True(response.IsSuccessStatusCode, $"{path} answered {(int)response.StatusCode}.");
            var entries = await own.OrderBy(l => l.At).ToListAsync();
            Assert.True(entries.Count == before + 1, $"{path} added {entries.Count - before} general access log entries; expected 1.");
            Assert.Equal((domain, HouseholdAccess.AdminExplorerTool, "allowed"), (entries[^1].Domain, entries[^1].Tool, entries[^1].Outcome));
        }
    }

    /// <summary>A page read by cursor is logged against the member it shows, like a numbered page.</summary>
    [DbFact]
    public async Task A_cursor_page_of_a_members_records_is_in_their_access_log()
    {
        var admin = fx.NewPerson("Owner");
        var member = fx.NewPerson("Other");
        var mailbox = Guid.NewGuid();
        await using (var core = fx.Core())
        {
            core.ConnectedMailboxes.Add(new ConnectedMailbox { Id = mailbox, OwnerPersonId = member.Id, Alias = "c-" + member.Id.ToString("N")[..8], TokenSecretId = "synthetic" });
            await core.SaveChangesAsync();
        }

        using (DbFixture.As(admin.Login))
            await Explorer().PageAsync(new("mail.mailbox", Filters: [new("id", "eq", mailbox.ToString())]), admin.Login, default);

        await using var log = fx.Core();
        var entry = await log.AccessLog.SingleAsync(l => l.SubjectId == member.Id);
        Assert.Equal(("mail.mailbox", HouseholdAccess.AdminExplorerTool, admin.Login, 1), (entry.Domain, entry.Tool, entry.Actor, entry.Count));
    }

    /// <summary>
    /// Cursor pages visit every row once, in the same order as one large page, across equal and empty sort values in both
    /// directions.
    /// </summary>
    [DbFact]
    public async Task Cursor_pages_visit_every_row_once_through_ties_and_nulls()
    {
        using var caller = DbFixture.As(fx.NewPerson("Owner").Login);
        var species = await NewPets("b", "a", null, "b", null, "c", "a");
        foreach (var sort in new string?[] { null, "breed", "-breed", "subject_id", "-subject_id" })
        {
            var all = await Page(new("pets.pet", Limit: 100, Sort: sort, Filters: [new("species", "eq", species)]));
            var expected = Ids(all);
            Assert.Equal(7, expected.Count);
            Assert.False(all.GetProperty("hasMore").GetBoolean());
            Assert.Equal(JsonValueKind.Null, all.GetProperty("nextCursor").ValueKind);

            var seen = new List<string>();
            string? cursor = null;
            do
            {
                var page = await Page(new("pets.pet", Limit: 2, Cursor: cursor, Sort: sort, Filters: [new("species", "eq", species)]));
                Assert.Equal(7, page.GetProperty("total").GetInt64());
                Assert.InRange(page.GetProperty("items").GetArrayLength(), 1, 2);
                seen.AddRange(Ids(page));
                cursor = page.GetProperty("nextCursor").GetString();
                Assert.Equal(cursor is not null, page.GetProperty("hasMore").GetBoolean());
            } while (cursor is not null && seen.Count <= 7);
            Assert.Equal(expected, seen);
        }
    }

    /// <summary>
    /// A cursor that was changed, made for another account, or sent with another table, search, filter or sort is refused,
    /// and so are limits and fields outside the contract.
    /// </summary>
    [DbFact]
    public async Task A_cursor_works_only_for_its_account_and_query_and_bad_requests_are_refused()
    {
        var owner = fx.NewPerson("Owner");
        var other = fx.NewPerson("Other");
        using var caller = DbFixture.As(owner.Login);
        var species = await NewPets("a", "b", "c");
        AdminRowsQuery first = new("pets.pet", Limit: 1, Sort: "breed", Filters: [new("species", "eq", species)]);
        var cursor = (await Page(first, owner.Login)).GetProperty("nextCursor").GetString()!;
        Assert.DoesNotContain(species, cursor);
        // The same account and query go on, at any page size.
        Assert.Equal(2, Ids(await Page(first with { Limit = 100, Cursor = cursor }, owner.Login)).Count);

        var tampered = cursor[..^8] + (cursor[^8] == 'A' ? 'B' : 'A') + cursor[^7..];
        foreach (var (request, account) in new (AdminRowsQuery, string)[]
        {
            (first with { Cursor = tampered }, owner.Login),
            (first with { Cursor = "not-a-cursor" }, owner.Login),
            (first with { Cursor = new string('A', ApiCursor.MaxLength + 1) }, owner.Login),
            (first with { Cursor = cursor }, other.Login),
            (first with { Cursor = cursor, Table = "core.data_subject", Sort = null, Filters = null }, owner.Login),
            (first with { Cursor = cursor, Sort = "-breed" }, owner.Login),
            (first with { Cursor = cursor, Search = "a" }, owner.Login),
            (first with { Cursor = cursor, Filters = [new("species", "eq", "another")] }, owner.Login),
        })
        {
            var refused = await Assert.ThrowsAsync<AdminRequestException>(() => Explorer().PageAsync(request, account, default));
            Assert.Contains("without a cursor", refused.Message);
            Assert.Equal(400, refused.Status);
        }

        foreach (var (request, named) in new (AdminRowsQuery, string)[]
        {
            (first with { Limit = 0 }, "limit is 0"),
            (first with { Limit = 101 }, "limit is 101"),
            (first with { Sort = "Breed,Color" }, "sort by"),
            (first with { Filters = [new("breed", "like", "x")] }, "op is not"),
            (first with { Filters = [.. Enumerable.Repeat(new AdminFilter("breed", "notnull", null), 11)] }, "at most 10"),
            (JsonSerializer.Deserialize<AdminRowsQuery>("""{"table":"pets.pet","page":2}""", JsonSerializerOptions.Web)!, "does not accept"),
        })
        {
            var refused = await Assert.ThrowsAsync<AdminRequestException>(() => Explorer().PageAsync(request, owner.Login, default));
            Assert.Contains(named, refused.Message);
        }
    }

    private async Task<JsonElement> Page(AdminRowsQuery query, string account = "synthetic-account") =>
        Json(await Explorer().PageAsync(query, account, default));

    private static List<string> Ids(JsonElement page) =>
        page.GetProperty("items").EnumerateArray().Select(r => r.GetProperty("subject_id").GetString()!).ToList();

    /// <summary>Adds one synthetic pet per breed under a species of their own, and returns the species.</summary>
    private async Task<string> NewPets(params string?[] breeds)
    {
        var species = "synthetic-" + Guid.NewGuid().ToString("N")[..12];
        await using var core = fx.Core();
        var subjects = breeds
            .Select((_, i) => new DataSubject { Kind = DataSubjectKind.Pet, DisplayName = $"{species}-{i}" })
            .ToList();
        core.DataSubjects.AddRange(subjects);
        await core.SaveChangesAsync();
        await using var pets = fx.Pets();
        for (var i = 0; i < breeds.Length; i++)
            pets.Pets.Add(new() { SubjectId = subjects[i].Id, Species = species, Breed = breeds[i] });
        await pets.SaveChangesAsync();
        return species;
    }

    /// <summary>
    /// A filtered total says whose records match even when none of them is on the returned page, so every such member is
    /// logged, with the number of their records that matched.
    /// </summary>
    [DbFact]
    public async Task A_filtered_count_is_logged_for_members_whose_rows_are_not_returned()
    {
        var admin = fx.NewPerson("Owner");
        var member = fx.NewPerson("Other");
        var alias = "past-" + member.Id.ToString("N")[..8];
        await using (var core = fx.Core())
        {
            for (var i = 0; i < 2; i++)
                core.ConnectedMailboxes.Add(new ConnectedMailbox { OwnerPersonId = member.Id, Alias = alias + i, TokenSecretId = "synthetic" });
            await core.SaveChangesAsync();
        }

        using (DbFixture.As(admin.Login))
        {
            var firstPage = Json(await Explorer().PageAsync(new("mail.mailbox", Limit: 1, Search: alias), admin.Login, default));
            Assert.Equal((2, 1), (firstPage.GetProperty("total").GetInt32(), firstPage.GetProperty("items").GetArrayLength()));
        }

        await using var log = fx.Core();
        var entry = await log.AccessLog.SingleAsync(l => l.SubjectId == member.Id);
        Assert.Equal(("mail.mailbox", admin.Login, 2), (entry.Domain, entry.Actor, entry.Count));
    }

    /// <summary>The catalog and status answer, and every listed table can be read and searched.</summary>
    [DbFact]
    public async Task Every_listed_table_can_be_read()
    {
        var (_, login, _) = fx.NewPerson("Owner");
        using var caller = DbFixture.As(login);
        var catalog = Json(await Explorer().CatalogAsync(default));
        Assert.Contains(catalog.GetProperty("tables").EnumerateArray(), t => t.GetProperty("name").GetString() == "health.resource");
        var status = Json(await Explorer().StatusAsync(default));
        Assert.Contains(status.GetProperty("migrations").EnumerateArray(), m => m.GetProperty("schema").GetString() == "core");
        foreach (var table in catalog.GetProperty("tables").EnumerateArray())
            await Explorer().PageAsync(new(table.GetProperty("name").GetString(), Limit: 1, Search: "a"), login, default);
    }
}
