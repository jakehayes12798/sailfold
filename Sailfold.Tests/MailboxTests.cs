using System.Net;
using System.Text.Json;
using Sailfold.Core.Configuration;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Gateway;
using Sailfold.Lens.Mail;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Protocol;

namespace Sailfold.Tests;

/// <summary>Stands in for Google's sign-in endpoints with synthetic tokens.</summary>
internal sealed class FakeGoogle : HttpMessageHandler
{
    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
    public string Scope { get; set; } = GoogleOAuth.Scope;
    public string? Error { get; set; }
    public List<string> Revoked { get; } = [];
    private int _issued;

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken
    )
    {
        var form = await request.Content!.ReadAsStringAsync(cancellationToken);
        if (request.RequestUri!.AbsolutePath == "/revoke")
        {
            Revoked.Add(form);
            return new(HttpStatusCode.OK);
        }
        var body =
            Status == HttpStatusCode.OK
                ? JsonSerializer.Serialize(
                    new
                    {
                        access_token = "synthetic-access",
                        refresh_token = $"synthetic-refresh-{++_issued}",
                        scope = Scope,
                    }
                )
                : JsonSerializer.Serialize(new { error = Error });
        return new(Status) { Content = new StringContent(body) };
    }
}

/// <summary>An in-memory secret store.</summary>
internal sealed class FakeSecrets : ISecretStore
{
    public Dictionary<string, string> Values { get; } =
        new() { ["client-id"] = "synthetic-client", ["client-secret"] = "synthetic-secret" };

    public Task<string> CreateAsync(string name, string value, CancellationToken ct)
    {
        var id = Guid.NewGuid().ToString("N");
        Values[id] = value;
        return Task.FromResult(id);
    }

    public Task<string> ReadAsync(string secretId, CancellationToken ct) =>
        Task.FromResult(Values[secretId]);

    public Task WriteAsync(string secretId, string value, CancellationToken ct)
    {
        Values[secretId] = value;
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string secretId, CancellationToken ct)
    {
        Values.Remove(secretId);
        return Task.CompletedTask;
    }
}

/// <summary>Records which Google tools were called.</summary>
internal sealed class FakeGmail : IGmailMcp
{
    public List<string> Calls { get; } = [];
    public List<IReadOnlyDictionary<string, object?>> Arguments { get; } = [];

    public Task<JsonElement> CallAsync(
        string accessToken,
        string tool,
        IReadOnlyDictionary<string, object?> arguments,
        CancellationToken ct
    )
    {
        Calls.Add(tool);
        Arguments.Add(arguments);
        return Task.FromResult(
            JsonSerializer.SerializeToElement(new { threads = Array.Empty<object>() })
        );
    }
}

/// <summary>Google sign-in requests, the consent page and tool result handling. No database.</summary>
public class MailboxProtocolTests
{
    [Fact]
    public void Consent_address_asks_only_for_read_access_with_pkce()
    {
        var url = GoogleOAuth.AuthorizeUrl(
            "synthetic-client",
            "https://gateway.test.example/google/callback",
            "s",
            "verifier"
        );

        Assert.Contains("scope=" + Uri.EscapeDataString(GoogleOAuth.Scope) + "&", url);
        Assert.Contains("code_challenge_method=S256", url);
        Assert.Contains("access_type=offline", url);
        Assert.DoesNotContain("verifier=", url);
    }

    [Fact]
    public async Task A_sign_in_without_read_permission_is_refused()
    {
        var oauth = new GoogleOAuth(new HttpClient(new FakeGoogle { Scope = "openid" }));

        var error = await Assert.ThrowsAsync<ToolException>(() =>
            oauth.ExchangeCodeAsync(
                "c",
                "s",
                "code",
                "https://gateway.test.example/google/callback",
                "v",
                default
            )
        );

        Assert.Contains("did not grant permission to read mail", error.Message);
    }

    [Fact]
    public async Task A_revoked_token_says_to_reconnect_without_repeating_it()
    {
        var oauth = new GoogleOAuth(
            new HttpClient(
                new FakeGoogle { Status = HttpStatusCode.BadRequest, Error = "invalid_grant" }
            )
        );

        var error = await Assert.ThrowsAsync<MailboxReconnectException>(() =>
            oauth.AccessTokenAsync("c", "s", "synthetic-refresh", default)
        );

        Assert.Contains("start_mailbox_connection", error.Message);
        Assert.DoesNotContain("synthetic-refresh", error.Message);
    }

    [Fact]
    public void A_google_tool_error_does_not_pass_on_its_text()
    {
        var result = new CallToolResult
        {
            IsError = true,
            Content = [new TextContentBlock { Text = "bad query: from:someone@example.invalid" }],
        };

        var error = Assert.Throws<ToolException>(() => GmailMcp.Read("search_threads", result));

        Assert.DoesNotContain("example.invalid", error.Message);
    }

    [Theory]
    [InlineData(false, "and no one else")]
    [InlineData(true, "Every adult")]
    public void The_consent_page_says_who_gets_access_and_encodes_names(
        bool shared,
        string expected
    )
    {
        var page = MailboxPages.Consent(
            new MailboxConsent(
                "<script>",
                "family",
                shared,
                "https://accounts.google.com/x?a=1&b=2"
            ),
            "<a href=\"next\">next</a>"
        );

        Assert.Contains(expected, page);
        Assert.DoesNotContain("<script>", page);
        // The page before the button holds no Google address; only the requester's browser is given it.
        Assert.DoesNotContain("accounts.google.com", page);
    }
}

/// <summary>Who may use which mailbox, against a real database with synthetic people.</summary>
public class MailboxAccessTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private sealed record Harness(
        MailboxService Service,
        FakeSecrets Secrets,
        FakeGoogle Google,
        FakeGmail Gmail
    );

    private Harness NewHarness()
    {
        var secrets = new FakeSecrets();
        var google = new FakeGoogle();
        var gmail = new FakeGmail();
        var options = new GoogleMailOptions
        {
            ClientIdSecretId = "client-id",
            ClientSecretId = "client-secret",
            TokenProjectId = "test-project",
            RedirectUri = "https://gateway.test.example/google/callback",
        };
        var service = new MailboxService(
            options,
            fx.Get<IDbContextFactory<CoreDbContext>>(),
            secrets,
            new GoogleOAuth(new HttpClient(google)),
            gmail,
            TimeProvider.System
        );
        return new(service, secrets, google, gmail);
    }

    // Aliases are unique per test so that shared mailboxes added by other tests in this class do not collide.
    private static string Alias() => "m-" + Guid.NewGuid().ToString("N")[..12];

    private static async Task<string> ConnectAsync(
        Harness h,
        string login,
        string alias,
        bool shared
    )
    {
        string url;
        using (DbFixture.As(login))
            url = (await h.Service.StartAsync(alias, shared)).Url;
        var state = url.Split("state=")[1];
        var (connected, message) = await h.Service.CompleteAsync(state, "synthetic-code", null);
        Assert.True(connected, message);
        return state;
    }

    [DbFact]
    public async Task A_personal_mailbox_is_its_owners_alone_and_a_shared_one_belongs_to_both_adults()
    {
        var h = NewHarness();
        var owner = fx.NewPerson();
        var other = fx.NewPerson();
        var personal = Alias();
        var family = Alias();
        await ConnectAsync(h, owner.Login, personal, shared: false);
        await ConnectAsync(h, owner.Login, family, shared: true);

        using (DbFixture.As(other.Login))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                h.Service.SearchAsync(personal, "newer_than:1d", 5)
            );
            Assert.Empty(h.Gmail.Calls);
            await h.Service.SearchAsync(family, "newer_than:1d", 5);
            Assert.Contains(await h.Service.ListAsync(), m =>
                m.Account == family && m.Shared && !m.Yours
            );
            Assert.DoesNotContain(await h.Service.ListAsync(), m => m.Account == personal);
        }

        await using var core = fx.Core();
        var log = await core
            .AccessLog.Where(e => e.Domain == MailboxService.Domain && e.SubjectId == owner.Id)
            .ToListAsync();
        Assert.Contains(log, e => e.Tool == "search_email" && e.Outcome == "allowed");
    }

    [DbFact]
    public async Task A_child_neither_sees_nor_creates_a_shared_mailbox()
    {
        var h = NewHarness();
        var parent = fx.NewPerson();
        var child = fx.NewPerson("C");
        await using (var core = fx.Core())
        {
            core.Guardianships.Add(
                new Guardianship
                {
                    GuardianId = parent.Id,
                    ChildId = child.Id,
                    StartsOn = new DateOnly(2020, 1, 1),
                }
            );
            await core.SaveChangesAsync();
        }
        var family = Alias();
        await ConnectAsync(h, parent.Login, family, shared: true);

        using var _ = DbFixture.As(child.Login);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            h.Service.SearchAsync(family, "x", 5)
        );
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            h.Service.StartAsync(Alias(), shared: true)
        );
    }

    [DbFact]
    public async Task A_call_without_an_account_names_the_next_step()
    {
        var h = NewHarness();
        using var _ = DbFixture.As(fx.NewPerson().Login);

        var error = await Assert.ThrowsAsync<ToolException>(() =>
            h.Service.GetMessageAsync(" ", "synthetic-id")
        );

        Assert.Contains("list_mailboxes", error.Message);
    }

    [DbFact]
    public async Task Reconnecting_replaces_the_token_without_a_second_mailbox_and_a_link_works_once()
    {
        var h = NewHarness();
        var owner = fx.NewPerson();
        var alias = Alias();
        var state = await ConnectAsync(h, owner.Login, alias, shared: false);
        await ConnectAsync(h, owner.Login, alias.ToUpperInvariant(), shared: false);

        Assert.False((await h.Service.CompleteAsync(state, "synthetic-code", null)).Connected);
        await using var core = fx.Core();
        var row = Assert.Single(
            await core.ConnectedMailboxes.Where(m => m.OwnerPersonId == owner.Id).ToListAsync()
        );
        Assert.Equal("synthetic-refresh-2", h.Secrets.Values[row.TokenSecretId]);
        Assert.Single(h.Secrets.Values.Values, v =>
            v.StartsWith("synthetic-refresh-", StringComparison.Ordinal)
        );
        Assert.Empty(h.Google.Revoked);
    }

    /// <summary>A browser that is not the requester's connects nothing and leaves no token behind.</summary>
    [DbTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_sign_in_finished_without_the_requesters_session_stores_nothing(bool otherMember)
    {
        var h = NewHarness();
        var owner = fx.NewPerson();
        Guid? browser = otherMember ? fx.NewPerson().Id : null;
        string state;
        using (DbFixture.As(owner.Login))
            state = (await h.Service.StartAsync(Alias(), false)).Url.Split("state=")[1];

        var (connected, message) = await h.Service.CompleteAsync(state, "synthetic-code", null, browser);

        Assert.False(connected);
        Assert.Contains("not signed in as the person who asked", message);
        Assert.DoesNotContain(h.Secrets.Values.Values, v => v.StartsWith("synthetic-refresh-", StringComparison.Ordinal));
        await using var core = fx.Core();
        Assert.False(await core.ConnectedMailboxes.AnyAsync(m => m.OwnerPersonId == owner.Id));
    }

    [DbFact]
    public async Task A_declined_or_refused_sign_in_stores_nothing()
    {
        var h = NewHarness();
        var owner = fx.NewPerson();
        using (DbFixture.As(owner.Login))
        {
            var declined = (await h.Service.StartAsync(Alias(), false)).Url.Split("state=")[1];
            Assert.False(
                (await h.Service.CompleteAsync(declined, null, "access_denied")).Connected
            );
            h.Google.Scope = "openid";
            var unticked = (await h.Service.StartAsync(Alias(), false)).Url.Split("state=")[1];
            Assert.False(
                (await h.Service.CompleteAsync(unticked, "synthetic-code", null)).Connected
            );
        }

        await using var core = fx.Core();
        Assert.False(await core.ConnectedMailboxes.AnyAsync(m => m.OwnerPersonId == owner.Id));
        Assert.Equal(2, h.Secrets.Values.Count);
    }

    [DbFact]
    public async Task Either_adult_can_disconnect_a_shared_mailbox_which_removes_the_token_and_stops_access()
    {
        var h = NewHarness();
        var owner = fx.NewPerson();
        var other = fx.NewPerson();
        var alias = Alias();
        await ConnectAsync(h, owner.Login, alias, shared: true);

        using (DbFixture.As(other.Login))
            Assert.True((await h.Service.DisconnectAsync(alias)).RevokedAtGoogle);

        Assert.Equal(2, h.Secrets.Values.Count);
        Assert.Single(h.Google.Revoked);
        using (DbFixture.As(owner.Login))
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                h.Service.SearchAsync(alias, "x", 5)
            );
        await using var core = fx.Core();
        Assert.True(
            await core.AccessLog.AnyAsync(e =>
                e.Tool == "disconnect_mailbox" && e.SubjectId == owner.Id
            )
        );
    }

    [DbFact]
    public async Task The_mail_tools_pass_each_argument_to_its_place()
    {
        var h = NewHarness();
        var tools = new MailTools(h.Service);
        var owner = fx.NewPerson();
        var alias = Alias();
        using var _ = DbFixture.As(owner.Login);

        using var started = JsonDocument.Parse(await tools.StartMailboxConnection(alias, shared: true));
        var state = started.RootElement.GetProperty("url").GetString()!.Split("state=")[1];
        Assert.True((await h.Service.CompleteAsync(state, "synthetic-code", null)).Connected);
        Assert.Contains(await h.Service.ListAsync(), m => m.Account == alias && m.Shared);
        Assert.Contains(alias, await tools.ListMailboxes());

        await tools.SearchEmail(alias, "newer_than:1d", 7);
        await tools.GetEmailMessage(alias, "synthetic-id");

        Assert.Equal(["search_threads", "get_message"], h.Gmail.Calls);
        Assert.Equal("newer_than:1d", h.Gmail.Arguments[0]["query"]);
        Assert.Equal(7, h.Gmail.Arguments[0]["pageSize"]);
        Assert.Equal("synthetic-id", h.Gmail.Arguments[1]["messageId"]);

        using var disconnected = JsonDocument.Parse(await tools.DisconnectMailbox(alias));
        Assert.Equal(alias, disconnected.RootElement.GetProperty("disconnected").GetString());
        Assert.DoesNotContain(alias, await tools.ListMailboxes());
    }
}
