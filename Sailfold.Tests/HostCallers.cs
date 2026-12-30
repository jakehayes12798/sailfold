using System.Security.Claims;
using Sailfold.Gateway;
using Microsoft.AspNetCore.Http;

namespace Sailfold.Tests;

/// <summary>The synthetic callers of the home server tools: one administrator and one member.</summary>
internal static class HostCallers
{
    /// <summary>The login that may read the home server's status.</summary>
    public const string Admin = "https://test.example/|admin";

    /// <summary>A login that may not.</summary>
    public const string Member = "https://test.example/|member";

    /// <summary>Gateway options naming <see cref="Admin">Admin</see> as the only administrator.</summary>
    /// <returns>The options.</returns>
    public static GatewayOptions Options() => new() { HostWatch = new() { Administrators = [Admin] } };

    /// <summary>A request signed in as a login, with write access.</summary>
    /// <param name="login">The issuer and subject, separated by <c>|</c>.</param>
    /// <returns>The request context.</returns>
    public static HttpContext Caller(string login)
    {
        var parts = login.Split('|', 2);
        return new DefaultHttpContext
        {
            User = new ClaimsPrincipal(
                new ClaimsIdentity(
                    [new("iss", parts[0]), new("sub", parts[1]), new(GatewayPolicy.AccessClaim, "write")],
                    "test"
                )
            ),
        };
    }

    /// <summary>Hands one request context to a tool under test.</summary>
    /// <param name="context">The request context.</param>
    public sealed class Accessor(HttpContext context) : IHttpContextAccessor
    {
        /// <inheritdoc/>
        public HttpContext? HttpContext { get; set; } = context;
    }
}
