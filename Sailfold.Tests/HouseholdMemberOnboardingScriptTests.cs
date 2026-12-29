namespace Sailfold.Tests;

/// <summary>Runs the household-member onboarding script checks as part of the solution test suite.</summary>
public sealed class HouseholdMemberOnboardingScriptTests
{
    /// <summary>Verifies index selection, subject reuse, issuer validation, and Auth0 secret preservation.</summary>
    [Fact]
    public async Task Household_member_onboarding_script_checks_pass()
    {
        var (exitCode, output, error) = await PwshScript.RunAsync(
            Path.Combine(TestRepository.Root(), "scripts", "test-add-household-member.ps1")
        );

        Assert.True(
            exitCode == 0,
            $"Household onboarding checks failed with exit code {exitCode}.{Environment.NewLine}{output}{Environment.NewLine}{error}"
        );
        Assert.Contains("Household member onboarding checks passed.", output);
    }
}
