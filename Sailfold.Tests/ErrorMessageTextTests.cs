using Sailfold.Gateway;
using Microsoft.AspNetCore.Http;

namespace Sailfold.Tests;

/// <summary>Messages that must name the cause and the next step.</summary>
public sealed class ErrorMessageTextTests
{
    /// <summary>A refused browser page is told why and what to do, even when its route has no wording of its own.</summary>
    /// <returns>A task that completes with the test.</returns>
    [Fact]
    public async Task Rate_limited_page_without_its_own_wording_still_explains_itself()
    {
        var context = new DefaultHttpContext();
        context.Request.Path = "/plaid/link";
        var body = new MemoryStream();
        context.Response.Body = body;

        await GatewayRateLimit.RejectedAsync(context, null, CancellationToken.None);

        var text = System.Text.Encoding.UTF8.GetString(body.ToArray());
        Assert.Contains("per-minute rate limit", text);
        Assert.Contains("Wait one minute", text);
    }
}
