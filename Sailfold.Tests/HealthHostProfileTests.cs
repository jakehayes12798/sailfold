using Sailfold.Lens.Health.Services;

namespace Sailfold.Tests;

/// <summary>A sign-in started on the host uses the same client settings as one started from chat. Values are synthetic.</summary>
public class HealthHostProfileTests
{
    private static HealthSystemOptions Options(HealthSystemDefinition system) =>
        new()
        {
            ClientId = "shared-client",
            ClientSecretId = "shared-secret-id",
            Systems = new() { ["example-health"] = system },
        };

    private static Task<string?> Read(string? id, string what, CancellationToken ct) =>
        Task.FromResult<string?>("value-of-" + id);

    /// <summary>A configured public client's own settings are used for its address, with no secret.</summary>
    [Fact]
    public async Task A_configured_public_client_supplies_its_own_settings_and_no_secret()
    {
        var options = Options(
            new()
            {
                Name = "Example Health",
                FhirBase = "https://fhir.example.org/R4/",
                ClientId = "own-client",
                PublicClient = true,
                TrustedAuthorizationHost = "login.example.org",
            }
        );

        var profile = await options.ResolveHostProfileAsync(
            "https://FHIR.example.org/R4",
            null,
            Read,
            default
        );

        Assert.Equal(
            new HealthClientProfile("own-client", null, null, true, "login.example.org"),
            profile
        );
    }

    /// <summary>A confidential system reads its configured secret, and a secret id passed by the caller replaces it.</summary>
    [Theory]
    [InlineData(null, "own-secret-id")]
    [InlineData("given-secret-id", "given-secret-id")]
    public async Task A_confidential_system_reads_its_secret_unless_one_is_given(
        string? given,
        string expected
    )
    {
        var options = Options(
            new()
            {
                Name = "Example Health",
                FhirBase = "https://fhir.example.org/R4",
                ClientSecretId = "own-secret-id",
            }
        );

        var profile = await options.ResolveHostProfileAsync(
            "https://fhir.example.org/R4",
            given,
            Read,
            default
        );

        Assert.Equal("shared-client", profile.ClientId);
        Assert.Equal(expected, profile.ClientSecretId);
        Assert.Equal("value-of-" + expected, profile.ClientSecret);
    }

    /// <summary>An address with no configured system uses the shared client, and names the missing setting when there is none.</summary>
    [Fact]
    public async Task An_unconfigured_address_uses_the_shared_settings_or_says_what_to_set()
    {
        var options = Options(
            new() { Name = "Example Health", FhirBase = "https://fhir.example.org/R4" }
        );

        var profile = await options.ResolveHostProfileAsync(
            "https://other.example.net/R4",
            null,
            Read,
            default
        );
        Assert.Equal("shared-client", profile.ClientId);
        Assert.Equal("value-of-shared-secret-id", profile.ClientSecret);
        Assert.Null(profile.ClientSecretId);

        options.ClientId = null;
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            options.ResolveHostProfileAsync("https://other.example.net/R4", null, Read, default)
        );
        Assert.Contains("Sailfold:HealthSystems:ClientId", error.Message);
    }
}
