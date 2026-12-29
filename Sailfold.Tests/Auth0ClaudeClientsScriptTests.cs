using System.Text.Json;
using System.Text.RegularExpressions;

namespace Sailfold.Tests;

/// <summary>Offline checks for <c>scripts/auth0-claude-clients.ps1</c>, using synthetic data and no tenant.</summary>
public sealed class Auth0ClaudeClientsScriptTests
{
    /// <summary>The imported stable identity is also named "Claude" and must never be offered for deletion.</summary>
    [Fact]
    public async Task Imported_identity_is_not_listed_as_a_stale_registration()
    {
        var clients = JsonSerializer.Serialize(
            new object[]
            {
                new { client_id = "stale-dcr-id", name = "Claude", is_first_party = false },
                new
                {
                    client_id = "imported-by-type",
                    name = "Claude",
                    is_first_party = false,
                    external_metadata_type = "cimd",
                },
                new
                {
                    client_id = "imported-by-url",
                    name = "Claude",
                    is_first_party = false,
                    external_client_id = "https://client.example.invalid/metadata.json",
                },
            }
        );

        var (exitCode, output) = await RunAsync("-ClientsJsonPath", clients);

        Assert.True(exitCode == 0, output);
        Assert.Contains("stale-dcr-id", output);
        Assert.DoesNotContain("imported-by-type", output);
        Assert.DoesNotContain("imported-by-url", output);
    }

    private const string Domain = "tenant.example.invalid";

    /// <summary>Only an answer that says registration is off passes the unknown-client check.</summary>
    [Theory]
    [InlineData(403, """{"message":"Dynamic Client Registration is not enabled"}""")]
    [InlineData(400, """{"error_description":"Dynamic registration is disabled for this tenant"}""")]
    [InlineData(404, """{"message":"Dynamic Application Registration is not available"}""")]
    public async Task Refused_registration_passes(int status, string body)
    {
        var (exitCode, output) = await CheckRefusalAsync(status, body);

        Assert.True(exitCode == 0, output);
        Assert.Contains("refused", output);
    }

    /// <summary>An accepted or unclear answer fails and says why. A bare error status can come from a proxy or a wrong host.</summary>
    [Theory]
    [InlineData(201, """{"client_id":"created-id"}""", "created-id")]
    [InlineData(401, "Unauthorized", "not a pass")]
    [InlineData(403, "Forbidden", "not a pass")]
    [InlineData(404, "Not Found", "not a pass")]
    [InlineData(400, "redirect_uris is not allowed", "not a pass")]
    [InlineData(429, "Too Many Requests", "not a pass")]
    [InlineData(500, "Server Error", "not a pass")]
    public async Task Accepted_or_unclear_registration_fails(int status, string body, string expected)
    {
        var (exitCode, output) = await CheckRefusalAsync(status, body);

        Assert.NotEqual(0, exitCode);
        Assert.Contains(expected, output);
    }

    /// <summary>A tenant that still registers unknown clients is named with what to delete and turn off.</summary>
    /// <returns>A task that completes with the test.</returns>
    [Fact]
    public async Task Open_registration_says_what_to_delete_and_turn_off()
    {
        var (_, output) = await CheckRefusalAsync(201, """{"client_id":"created-id"}""");

        // PowerShell may wrap the long message anywhere, so the spacing is ignored.
        var text = Regex.Replace(output, @"[\s|]", "");
        foreach (var part in (string[])
            [
                "Open registration is still ON",
                "Delete that application in Applications",
                "turn off Dynamic Client Registration",
                "'Close open connector registration'), then run this check again.",
            ])
            Assert.Contains(Regex.Replace(part, @"\s", ""), text);
    }

    /// <summary>A refusal from a host that is not the named tenant proves nothing about the tenant.</summary>
    [Fact]
    public async Task Refusal_from_another_issuer_fails()
    {
        var (exitCode, output) = await CheckRefusalAsync(
            403,
            "Dynamic Client Registration is not enabled",
            "https://other.example.invalid/"
        );

        Assert.NotEqual(0, exitCode);
        Assert.Contains("not a pass", output);
        Assert.Contains("other.example.invalid", output);
    }

    /// <summary>Claude uses its published identity only when the tenant advertises CIMD and allows public clients.</summary>
    [Theory]
    [InlineData(true, new[] { "none" }, "yes")]
    [InlineData(true, new[] { "client_secret_post" }, "no")]
    [InlineData(false, new[] { "none" }, "no")]
    public async Task Published_identity_needs_both_metadata_values(bool cimd, string[] methods, string usable)
    {
        var (exitCode, output) = await CheckMetadataAsync(cimd, methods);

        Assert.True(exitCode == 0, output);
        Assert.Contains($"Claude identity: {usable}", output);
        Assert.DoesNotContain("/confidential_client", output);
    }

    /// <summary>A tenant that lists private_key_jwt may be given Claude's second identity, so the script names it.</summary>
    [Fact]
    public async Task Private_key_jwt_names_the_second_identity()
    {
        var (exitCode, output) = await CheckMetadataAsync(true, ["none", "private_key_jwt"]);

        Assert.True(exitCode == 0, output);
        Assert.Contains("https://claude.ai/oauth/mcp-oauth-client-metadata/confidential_client", output);
    }

    private static Task<(int ExitCode, string Output)> CheckMetadataAsync(bool cimd, string[] methods) =>
        RunAsync(
            "-MetadataJsonPath",
            JsonSerializer.Serialize(
                new { client_id_metadata_document_supported = cimd, token_endpoint_auth_methods_supported = methods }
            )
        );

    private static Task<(int ExitCode, string Output)> CheckRefusalAsync(
        int status,
        string body,
        string issuer = $"https://{Domain}/"
    ) =>
        RunAsync(
            "-RegistrationResponseJsonPath",
            JsonSerializer.Serialize(new { status, body, issuer }),
            "-Domain",
            Domain
        );

    private static async Task<(int ExitCode, string Output)> RunAsync(
        string parameter,
        string json,
        params string[] extra
    )
    {
        var inputPath = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(inputPath, json);
            var (exitCode, standardOutput, standardError) = await PwshScript.RunAsync(
                Path.Combine(TestRepository.Root(), "scripts", "auth0-claude-clients.ps1"),
                [parameter, inputPath, .. extra],
                startInfo =>
                {
                    // A developer's own tenant setting must not turn an offline check into a network call.
                    startInfo.Environment.Remove("SAILFOLD_AUTH0_DOMAIN");
                    startInfo.Environment["NO_COLOR"] = "1";
                }
            );
            var output = standardOutput + standardError;
            // PowerShell wraps a long error across "|" margins; join it so a phrase can be matched.
            return (exitCode, Regex.Replace(output, @"\x1b\[[0-9;]*m|\s*\n\s*(\|\s*)?|\s+", " "));
        }
        finally
        {
            File.Delete(inputPath);
        }
    }
}
