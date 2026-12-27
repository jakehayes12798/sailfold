using System.Net;
using System.Security.Claims;
using Sailfold.Gateway;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Sailfold.Tests;

/// <summary>One caller's traffic must not use up the capacity other callers depend on.</summary>
public sealed class GatewayRateLimitOrderTests
{
    private const string Caller = "X-Forwarded-For";
    private const string Known = "X-Test-Known";

    /// <summary>Requests over one address's share do not count against the route.</summary>
    [Fact]
    public async Task Requests_refused_for_one_address_leave_the_route_open_to_others()
    {
        await using var app = await StartAsync();
        using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        // The "mcp" route allows one address 120 a minute and all callers together 600.
        var flood = await SendAsync(http, 700, "203.0.113.1");

        Assert.Equal(120, flood.Count(status => status == HttpStatusCode.OK));
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(http, 1, "203.0.113.2"))[0]);
    }

    /// <summary>A household member is still served when other traffic has filled the route.</summary>
    [Fact]
    public async Task Anonymous_traffic_cannot_use_up_the_capacity_of_known_callers()
    {
        await using var app = await StartAsync();
        using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        for (var address = 1; address <= 5; address++)
            await SendAsync(http, 120, $"198.51.100.{address}");

        Assert.Equal(
            HttpStatusCode.TooManyRequests,
            (await SendAsync(http, 1, "198.51.100.200"))[0]
        );
        Assert.Equal(
            HttpStatusCode.OK,
            (await SendAsync(http, 1, "198.51.100.201", known: true))[0]
        );
    }

    private static async Task<List<HttpStatusCode>> SendAsync(
        HttpClient http,
        int count,
        string address,
        bool known = false
    )
    {
        var statuses = new List<HttpStatusCode>(count);
        for (var i = 0; i < count; i++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/mcp");
            request.Headers.Add(Caller, address);
            if (known)
                request.Headers.Add(Known, "true");
            using var response = await http.SendAsync(request);
            statuses.Add(response.StatusCode);
        }
        return statuses;
    }

    private static async Task<WebApplication> StartAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.Configure<ForwardedHeadersOptions>(GatewayForwardedHeaders.Configure);
        builder.Services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.AddGatewayLimits(context =>
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown"
            );
        });
        var app = builder.Build();
        app.UseForwardedHeaders();
        app.Use(
            (context, next) =>
            {
                if (context.Request.Headers.ContainsKey(Known))
                    context.User = new ClaimsPrincipal(
                        new ClaimsIdentity([new(GatewayPolicy.AccessClaim, "read")], "test")
                    );
                return next();
            }
        );
        app.UseRateLimiter();
        app.MapGet("/mcp", () => "ok").RequireRateLimiting("mcp");
        await app.StartAsync();
        return app;
    }
}
