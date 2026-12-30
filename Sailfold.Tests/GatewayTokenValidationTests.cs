using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Sailfold.Gateway;

namespace Sailfold.Tests;

/// <summary>
/// The real Gateway's token validation, as Program.cs configures it for an identity provider: started in Production as its
/// own process against a synthetic authority on loopback, with keys made for this run.
/// </summary>
public sealed class GatewayTokenValidationTests
{
    private const string Audience = "synthetic-api";
    private const string KeyId = "synthetic-key";

    /// <summary>The Gateway accepts a token from its authority and answers 401 to each token that fails one check.</summary>
    [Fact]
    public async Task Only_a_current_token_from_the_authority_for_this_api_is_accepted()
    {
        using var trusted = RSA.Create(2048);
        using var untrusted = RSA.Create(2048);
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls($"http://127.0.0.1:{AdminExplorerGateTests.FreePort()}");
        await using var authority = builder.Build();
        var issuer = authority.Configuration["urls"]!.TrimEnd('/') + "/";
        var publicKey = trusted.ExportParameters(includePrivateParameters: false);
        authority.MapGet("/.well-known/openid-configuration", () => Results.Json(new { issuer, jwks_uri = issuer + "keys" }));
        authority.MapGet("/keys", () => Results.Json(new
        {
            keys = new[]
            {
                new
                {
                    kty = "RSA",
                    use = "sig",
                    alg = "RS256",
                    kid = KeyId,
                    n = Base64UrlEncoder.Encode(publicKey.Modulus),
                    e = Base64UrlEncoder.Encode(publicKey.Exponent),
                },
            },
        }));
        await authority.StartAsync();

        var signed = Signed(trusted);
        var symmetric = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(new string('k', 64))) { KeyId = KeyId },
            SecurityAlgorithms.HmacSha256
        );
        (string Case, string? Token, HttpStatusCode Status)[] cases =
        [
            ("current token", Token(issuer, Audience, signed), HttpStatusCode.OK),
            ("no token", null, HttpStatusCode.Unauthorized),
            ("another issuer", Token("https://other.example.test/", Audience, signed), HttpStatusCode.Unauthorized),
            ("another audience", Token(issuer, "another-api", signed), HttpStatusCode.Unauthorized),
            ("expired", Token(issuer, Audience, signed, expiresIn: TimeSpan.FromHours(-1)), HttpStatusCode.Unauthorized),
            ("another key under the same key id", Token(issuer, Audience, Signed(untrusted)), HttpStatusCode.Unauthorized),
            ("shared-secret signature", Token(issuer, Audience, symmetric), HttpStatusCode.Unauthorized),
            ("unsigned", Token(issuer, Audience, null), HttpStatusCode.Unauthorized),
            (
                "locally minted development token",
                DevTokens.Mint(new GatewayOptions { Audience = Audience, DevSigningKey = new string('k', 64) }, "alex"),
                HttpStatusCode.Unauthorized
            ),
        ];

        var folder = Directory.CreateTempSubdirectory("sf-gateway-").FullName;
        try
        {
            var address = $"http://127.0.0.1:{AdminExplorerGateTests.FreePort()}";
            using var client = GatewayRouteTests.Client(address);
            using var gateway = GatewayRouteTests.Launch(
                folder,
                new Dictionary<string, object>
                {
                    ["Gateway"] = new
                    {
                        ListenUrl = address,
                        PublicUrl = "https://gateway.example.test",
                        Authority = issuer,
                        Audience,
                        Users = new[] { new { Subject = issuer + "|alex", Name = "Alex", Access = "read" } },
                    },
                    // Nothing listens on port 1, so no route and no background worker can reach a database.
                    ["Sailfold:Database:ConnectionString"] = "Host=127.0.0.1;Port=1;Database=none;Username=none;Timeout=1",
                    ["Sailfold:Documents:Root"] = Path.Combine(folder, "documents"),
                    ["Sailfold:Logging:FilePath"] = Path.Combine(folder, "gateway.log"),
                },
                "Production",
                out var log,
                // The synthetic authority is plain HTTP. The framework reads this one setting from configuration, and
                // Program.cs still sets the authority, audience and validation parameters itself.
                ("Authentication__Schemes__Bearer__RequireHttpsMetadata", "false")
            );
            try
            {
                await GatewayRouteTests.Ready(gateway, client, log);
                var wrong = new List<string>();
                foreach (var (name, token, status) in cases)
                {
                    using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
                    {
                        Content = new StringContent(
                            """{"jsonrpc":"2.0","id":1,"method":"tools/list"}""",
                            Encoding.UTF8,
                            "application/json"
                        ),
                    };
                    request.Headers.Accept.ParseAdd("application/json");
                    request.Headers.Accept.ParseAdd("text/event-stream");
                    if (token is not null)
                        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    using var response = await client.SendAsync(request);
                    if (response.StatusCode != status)
                        wrong.Add($"{name}: {(int)response.StatusCode}, expected {(int)status}");
                }
                string said;
                lock (log)
                    said = log.ToString();
                Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong) + Environment.NewLine + said);
            }
            finally
            {
                gateway.Kill(entireProcessTree: true);
                await gateway.WaitForExitAsync();
            }
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static SigningCredentials Signed(RSA key) =>
        new(new RsaSecurityKey(key) { KeyId = KeyId }, SecurityAlgorithms.RsaSha256);

    private static string Token(string issuer, string audience, SigningCredentials? credentials, TimeSpan? expiresIn = null)
    {
        var expires = DateTime.UtcNow + (expiresIn ?? TimeSpan.FromHours(1));
        return new JsonWebTokenHandler().CreateToken(
            new SecurityTokenDescriptor
            {
                Issuer = issuer,
                Audience = audience,
                IssuedAt = expires.AddHours(-2),
                NotBefore = expires.AddHours(-2),
                Expires = expires,
                Claims = new Dictionary<string, object> { ["sub"] = "alex" },
                SigningCredentials = credentials,
            }
        );
    }
}
