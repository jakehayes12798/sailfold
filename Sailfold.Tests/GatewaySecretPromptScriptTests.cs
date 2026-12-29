namespace Sailfold.Tests;

/// <summary>Runs the Gateway BWS prompt checks as part of the solution test suite.</summary>
public sealed class GatewaySecretPromptScriptTests
{
    /// <summary>Verifies the prompt manifest, release ordering, cancellation, reprompt, and safe diagnostics.</summary>
    [Fact]
    public async Task Gateway_secret_prompt_checks_pass()
    {
        var (exitCode, output, error) = await PwshScript.RunAsync(
            Path.Combine(TestRepository.Root(), "scripts", "test-gateway-secret-prompts.ps1")
        );

        Assert.True(
            exitCode == 0,
            $"Gateway BWS prompt checks failed with exit code {exitCode}.{Environment.NewLine}{output}{Environment.NewLine}{error}"
        );
        Assert.Contains("Gateway secret prompt checks passed.", output);
    }
}
