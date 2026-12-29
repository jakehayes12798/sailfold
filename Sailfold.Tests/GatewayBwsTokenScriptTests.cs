namespace Sailfold.Tests;

/// <summary>Runs the gateway Secrets Manager token script checks as part of the solution test suite.</summary>
public sealed class GatewayBwsTokenScriptTests
{
    /// <summary>
    /// Verifies the installer refuses to fall back to the host token, rejects a gateway token equal to the host token,
    /// keeps the host token out of the settings file, and never prints a token.
    /// </summary>
    [Fact]
    public async Task Gateway_bws_token_script_checks_pass()
    {
        var (exitCode, output, error) = await PwshScript.RunAsync(
            Path.Combine(TestRepository.Root(), "scripts", "test-gateway-bws-token.ps1")
        );

        Assert.True(
            exitCode == 0,
            $"Gateway BWS token checks failed with exit code {exitCode}.{Environment.NewLine}{output}{Environment.NewLine}{error}"
        );
        Assert.Contains("Gateway BWS token checks passed.", output);
    }
}
