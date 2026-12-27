using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using Sailfold.Core.Import;
using Sailfold.Data;
using Sailfold.Gateway;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Sailfold.Tests;

/// <summary>The web player's audio route behind the real sign-in pipeline, with synthetic members and recordings.</summary>
public sealed class WebRecordingEndpointTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private static readonly (string, string) SameOrigin = ("Sec-Fetch-Site", "same-origin");

    /// <summary>The player's request needs a session and the browser's word that this site asked; nothing else is accepted.</summary>
    [Fact]
    public async Task Audio_is_refused_without_a_session_or_from_outside_the_site()
    {
        await using var host = await Start(
            new CallRecordingService(null!, "", new DocumentFiles())
        );
        var path = Audio(Guid.NewGuid());
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await host.Send(HttpMethod.Get, path, null, SameOrigin)).StatusCode
        );

        await host.SignIn("google-oauth2|alex");
        foreach (var site in new[] { "cross-site", "same-site", "none" })
            Assert.Equal(
                HttpStatusCode.Forbidden,
                (await host.Send(HttpMethod.Get, path, null, ("Sec-Fetch-Site", site))).StatusCode
            );
        // A browser that sends no fetch metadata has to prove itself the ordinary way, which an audio element cannot.
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Send(HttpMethod.Get, path)).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (
                await host.Send(
                    HttpMethod.Get,
                    path,
                    null,
                    SameOrigin,
                    ("Origin", "https://attacker.example")
                )
            ).StatusCode
        );
        // The exemption covers this route only.
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await host.Send(HttpMethod.Post, "/mcp", null, SameOrigin)).StatusCode
        );
    }

    /// <summary>An owner plays and seeks. Another member is refused until a recording share, and again as soon as it is revoked.</summary>
    [DbFact]
    public async Task Audio_supports_ranges_and_follows_the_share_on_every_request()
    {
        var root = Path.Combine(fx.DocumentRoot, "web-recording-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var service = new CallRecordingService(
            fx.Get<IDbContextFactory<CoreDbContext>>(),
            root,
            new DocumentFiles(RandomNumberGenerator.GetBytes(32))
        );
        var owner = Member();
        var viewer = Member();
        var audio = SyntheticAudio.Wav(3);
        var bytes = audio.ToArray();
        Guid recordingId;
        using (DbFixture.As(owner.Login))
        {
            using var upload = await service.PreviewUploadAsync(
                new RecordingImport(
                    "me",
                    "fixture.wav",
                    "Synthetic clinic",
                    null,
                    null,
                    null,
                    null,
                    null,
                    null,
                    null
                ),
                audio
            );
            recordingId = (await service.ConfirmUploadAsync(upload)).Recording.Id;
        }
        await using var host = await Start(service, owner, viewer);
        var path = Audio(recordingId);

        await host.SignIn(owner.Subject);
        var whole = await host.Send(HttpMethod.Get, path, null, SameOrigin);
        Assert.Equal(HttpStatusCode.OK, whole.StatusCode);
        Assert.Equal("audio/wav", whole.Content.Headers.ContentType!.MediaType);
        Assert.Equal("no-store", whole.Headers.CacheControl!.ToString());
        Assert.Equal(bytes, await whole.Content.ReadAsByteArrayAsync());

        var part = await host.Send(HttpMethod.Get, path, null, SameOrigin, ("Range", "bytes=100-199"));
        Assert.Equal(HttpStatusCode.PartialContent, part.StatusCode);
        Assert.Equal(bytes.Length, part.Content.Headers.ContentRange!.Length);
        Assert.Equal(bytes[100..200], await part.Content.ReadAsByteArrayAsync());
        Assert.Equal(
            HttpStatusCode.RequestedRangeNotSatisfiable,
            (
                await host.Send(
                    HttpMethod.Get,
                    path,
                    null,
                    SameOrigin,
                    ("Range", $"bytes={bytes.Length}-")
                )
            ).StatusCode
        );

        await host.SignIn(viewer.Subject);
        async Task<HttpStatusCode> Play() =>
            (
                await host.Send(HttpMethod.Get, path, null, SameOrigin, ("Range", "bytes=0-99"))
            ).StatusCode;
        Assert.Equal(HttpStatusCode.NotFound, await Play());
        var grant = new AccessGrant
        {
            HouseholdId = fx.HouseholdId,
            SubjectId = owner.Id,
            GranteeId = viewer.Id,
            Domain = CallRecordingService.Domain,
        };
        await using (var db = fx.Core())
        {
            db.AccessGrants.Add(grant);
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.PartialContent, await Play());
        await using (var db = fx.Core())
        {
            grant.RevokedAt = DateTimeOffset.UtcNow;
            db.AccessGrants.Update(grant);
            await db.SaveChangesAsync();
        }
        var revoked = await host.Send(HttpMethod.Get, path, null, SameOrigin, ("Range", "bytes=0-99"));
        Assert.Equal(HttpStatusCode.NotFound, revoked.StatusCode);
        var error = await revoked.Content.ReadAsStringAsync();
        Assert.Contains("choose an available item", error);
        Assert.DoesNotContain(".wav", error);
        // The problem names the requested address and nothing about where the recording is stored.
        var problem = System.Text.Json.Nodes.JsonNode.Parse(error)!.AsObject();
        Assert.Equal(path, (string?)problem["instance"]);
        problem.Remove("instance");
        Assert.DoesNotContain("recordings/", problem.ToJsonString());

        await using var check = fx.Core();
        var log = await check
            .AccessLog.Where(e => e.Actor == viewer.Login && e.Tool == "web_call_recording_playback")
            .Select(e => e.Outcome)
            .ToListAsync();
        Assert.Equal(1, log.Count(o => o == "allowed"));
        Assert.Equal(2, log.Count(o => o == "denied"));
    }

    /// <summary>A token that is not a web session is refused, so it cannot go around the phone's session checks.</summary>
    [Fact]
    public async Task A_bearer_identity_cannot_use_the_web_route()
    {
        await using var host = await Start(
            new CallRecordingService(null!, "", new DocumentFiles())
        );
        var endpoint = host.Endpoints.Single(e =>
            e.RoutePattern.RawText == "/web/recordings/{recordingId:guid}/audio"
        );
        await using var scope = new ServiceCollection()
            .AddLogging()
            .AddSingleton(new CallRecordingService(null!, "", new DocumentFiles()))
            .BuildServiceProvider();
        var context = new DefaultHttpContext
        {
            RequestServices = scope,
            User = new ClaimsPrincipal(
                new ClaimsIdentity([new(GatewayPolicy.AccessClaim, "write")], "Bearer")
            ),
        };
        context.Request.Scheme = "https";
        context.Request.RouteValues["recordingId"] = Guid.NewGuid().ToString();
        context.Response.Body = new MemoryStream();
        await endpoint.RequestDelegate!(context);
        Assert.Equal(401, context.Response.StatusCode);
    }

    private static string Audio(Guid id) => $"/web/recordings/{id}/audio";

    /// <summary>A person whose login is one the synthetic identity provider can sign in.</summary>
    private (Guid Id, string Subject, string Login) Member()
    {
        var person = fx.NewPerson();
        var subject = "google-oauth2|" + Guid.NewGuid().ToString("N");
        var login = "https://idp.test/|" + subject;
        using var core = fx.Core();
        core.PersonAccounts.Add(
            new PersonAccount
            {
                HouseholdId = fx.HouseholdId,
                Login = login,
                PersonId = person.Id,
            }
        );
        core.SaveChanges();
        return (person.Id, subject, login);
    }

    private static Task<WebAppTests.Host> Start(
        CallRecordingService service,
        params (Guid Id, string Subject, string Login)[] members
    ) =>
        WebAppTests.Host.StartAsync(
            configure: o =>
            {
                foreach (var member in members)
                    o.Users =
                    [
                        .. o.Users,
                        new() { Subject = member.Login, Name = "Synthetic", Access = "read" },
                    ];
            },
            services: s => s.AddSingleton(service),
            map: app => app.MapWebRecordings()
        );
}
