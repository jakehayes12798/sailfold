using System.Net;
using Sailfold.Gateway;
using Microsoft.AspNetCore.Http;

namespace Sailfold.Tests;

/// <summary>The versioned addresses answer as the older ones do, under the same sign-in and error rules.</summary>
public sealed class ApiRoutesTests
{
    /// <summary>A path rule written for a route covers both of its addresses, and nothing that only looks versioned.</summary>
    [Theory]
    [InlineData("/api/v1/web/admin/rows", "/web/admin/rows")]
    [InlineData("/API/V1/attachments", "/attachments")]
    [InlineData("/web/session", "/web/session")]
    [InlineData("/api/v10/web", "/api/v10/web")]
    [InlineData("/api/web", "/api/web")]
    public void The_version_prefix_is_removed(string path, string expected)
    {
        Assert.Equal(expected, ApiRoutes.Unversioned(path).Value);
        Assert.True(ApiProblem.IsJsonApi(new PathString("/api/v1/anything")));
    }

    /// <summary>
    /// The web session signs in on a versioned address, a change there still needs the CSRF token, and an address nothing
    /// is mapped to answers Problem Details.
    /// </summary>
    [Fact]
    public async Task The_web_session_and_its_csrf_rule_apply_to_versioned_addresses()
    {
        await using var host = await WebAppTests.Host.StartAsync();
        var csrf = await host.SignIn("google-oauth2|alex");

        var session = await host.Send(HttpMethod.Get, "/api/v1/web/session");
        Assert.Contains("\"signedIn\":true", await session.Content.ReadAsStringAsync());

        var forged = await host.Send(HttpMethod.Post, "/api/v1/web/signout");
        Assert.Equal(HttpStatusCode.Forbidden, forged.StatusCode);
        Assert.Contains(ProblemCodes.CsrfRejected, await forged.Content.ReadAsStringAsync());

        var missing = await host.Send(HttpMethod.Get, "/api/v1/nothing", csrf);
        Assert.Equal(ApiProblem.ContentType, missing.Content.Headers.ContentType!.MediaType);

        Assert.Equal(HttpStatusCode.OK, (await host.Send(HttpMethod.Post, "/api/v1/web/signout", csrf)).StatusCode);
        Assert.Contains("\"signedIn\":false", await (await host.Send(HttpMethod.Get, "/web/session")).Content.ReadAsStringAsync());
    }
}
