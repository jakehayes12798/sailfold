using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;
using Sailfold.Lens.Health.Services;
using Sailfold.Lens.Wellness.Services;
using Microsoft.AspNetCore.RateLimiting;

namespace Sailfold.Gateway;

/// <summary>
/// The rate limits of the Gateway's routes. A request's policy is read from the endpoint that routing resolved, not from
/// the URL text, so a trailing slash or other spelling that still reaches the same handler cannot slip past the limits.
/// </summary>
public static class GatewayRateLimit
{
    /// <summary>The policy of the health system callback and connection pages.</summary>
    public const string HealthCallbackLimit = "health-systems-callback";

    /// <summary>The policy of the Plaid Link page.</summary>
    public const string PlaidLinkLimit = "plaid-link";

    /// <summary>The policy of Plaid's webhook.</summary>
    public const string PlaidWebhookLimit = "plaid-webhook";

    /// <summary>The policy of the hosted Plaid Link page's callback.</summary>
    public const string PlaidCallbackLimit = "plaid-callback";

    /// <summary>The policy of the credit report import pages.</summary>
    public const string CreditReportImportLimit = "credit-report-import";

    /// <summary>The policy of <c>/mcp</c>.</summary>
    public const string McpLimit = "mcp";

    /// <summary>What a refused request is told when its route has no wording of its own.</summary>
    internal const string DefaultExplanation =
        "Too many requests reached the per-minute rate limit for this page. Wait one minute, then reload the page or try the step again.";

    /// <summary>Requests per minute for each policy: one caller's share, and the backstop over all callers.</summary>
    private static readonly Dictionary<string, (int PerCaller, int Backstop)> Limits = new()
    {
        [HealthCallbackLimit] = (30, 300),
        [MailboxPages.Limit] = (30, 120),
        [PlaidLinkLimit] = (30, 120),
        [PlaidWebhookLimit] = (120, 600),
        [PlaidCallbackLimit] = (30, 120),
        [InboundWebhookEndpoints.DeliveryLimit] = (120, 600),
        [InboundWebhookEndpoints.SetupLimit] = (30, 120),
        [SmartHomeConnectPage.Limit] = (20, 120),
        [SmartHomeConfirmPage.Limit] = (20, 120),
        [CreditReportImportLimit] = (10, 120),
        [PetCareShareEndpoint.Limit] = (30, 120),
        [McpLimit] = (120, 600),
        [MobileRecordingEndpoint.Limit] = (30, 120),
        [WebRecordingEndpoint.Limit] = (120, 600),
        // One question keeps the graphics card busy for seconds, so this is far lower than /mcp.
        [LocalChatEndpoint.Limit] = (20, 60),
        [AttachmentEndpoint.Limit] = (120, 600),
        [HealthConnectImporter.ImportName] = (10, 120),
        [UsageImporter.ImportName] = (30, 120),
        [LocationEndpoint.Limit] = (12, 120),
        [WebSignIn.SignInLimit] = (10, 120),
        [WebSignIn.SessionLimit] = (120, 600),
        [Admin.AdminWeb.Limit] = (120, 600),
    };

    /// <summary>The policy name the resolved endpoint was mapped with (for example "plaid-webhook" or "mcp"); null when the endpoint has none.</summary>
    public static string? RouteName(HttpContext context) =>
        context.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName;

    /// <summary>
    /// Answers a refused request: Problem Details on the JSON API, and elsewhere the explanation as <c>error</c>, or
    /// <see cref="DefaultExplanation">DefaultExplanation</see> when the route has none.
    /// </summary>
    /// <param name="context">The refused request, already carrying status 429.</param>
    /// <param name="explanation">What reached the limit and what to do next, when the route has its own wording.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The write.</returns>
    internal static async Task RejectedAsync(
        HttpContext context,
        string? explanation,
        CancellationToken cancellationToken
    )
    {
        if (ApiProblem.IsJsonApi(context.Request.Path))
            await ApiProblem.WriteAsync(context, StatusCodes.Status429TooManyRequests, explanation);
        else
            await context.Response.WriteAsJsonAsync(
                new { error = explanation ?? DefaultExplanation },
                cancellationToken
            );
    }

    /// <summary>
    /// The name an address is counted under. A public IPv6 address is counted with its /64, which one subscriber controls as a
    /// whole; private IPv6 addresses (a tailnet's) keep their own count, as do IPv4 addresses.
    /// </summary>
    /// <param name="address">The caller's address, if known.</param>
    /// <returns>The partition name.</returns>
    public static string AddressPartition(IPAddress? address)
    {
        if (address is null)
            return "unknown";
        if (address.IsIPv4MappedToIPv6)
            return address.MapToIPv4().ToString();
        if (
            address.AddressFamily != AddressFamily.InterNetworkV6
            || address.IsIPv6UniqueLocal
            || IPAddress.IsLoopback(address)
        )
            return address.ToString();
        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return $"{new IPAddress(bytes)}/64";
    }

    /// <summary>
    /// Registers every route's limits. A request is counted against its caller first, so one refused there never reaches the
    /// route's backstop, and signed-in household members have a backstop that other traffic cannot use up.
    /// </summary>
    /// <param name="options">The rate limiter options to configure.</param>
    /// <param name="callerPartition">Names the caller a request is counted against.</param>
    public static void AddGatewayLimits(
        this RateLimiterOptions options,
        Func<HttpContext, string> callerPartition
    )
    {
        // Both limits live in the global limiter because it runs before an endpoint's own policy, and order matters here.
        options.GlobalLimiter = PartitionedRateLimiter.CreateChained(
            PartitionedRateLimiter.Create<HttpContext, string>(context =>
                RouteName(context) is { } route && Limits.TryGetValue(route, out var limit)
                    ? PerMinute($"{route}|{callerPartition(context)}", limit.PerCaller)
                    : RateLimitPartition.GetNoLimiter("unlimited")
            ),
            PartitionedRateLimiter.Create<HttpContext, string>(context =>
            {
                if (RouteName(context) is not { } route)
                    return RateLimitPartition.GetNoLimiter("unlimited");
                var audience = context.User.HasClaim(c => c.Type == GatewayPolicy.AccessClaim)
                    ? "known"
                    : "other";
                return PerMinute(
                    $"{route}|{audience}",
                    Limits.TryGetValue(route, out var limit) ? limit.Backstop : 120
                );
            })
        );
        // Endpoints name their policy to select the limits above; the policies themselves add nothing.
        foreach (var policy in Limits.Keys)
            options.AddPolicy(policy, _ => RateLimitPartition.GetNoLimiter(policy));
    }

    private static RateLimitPartition<string> PerMinute(string key, int permits) =>
        RateLimitPartition.GetFixedWindowLimiter(
            key,
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permits,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }
        );
}
