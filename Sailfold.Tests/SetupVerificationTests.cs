using Sailfold.Core;
using Sailfold.Lens.Bills;
using Sailfold.Core.Configuration;
using Sailfold.Gateway;
using Sailfold.Lens.Finance;
using Sailfold.Lens.Health;
using Sailfold.Lens.Pets;
using Sailfold.Lens.SmartHome;
using Sailfold.Lens.Vehicles;
using Sailfold.Lens.Wellness;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Sailfold.Tests;

public class SetupVerificationTests(DbFixture fixture) : IClassFixture<DbFixture>
{
    [Fact]
    public void MissingDatabaseSettingNamesNextStepAndConfiguredReportRedactsValue()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        var missing = SetupVerification.CheckDatabaseSetting(config);
        Assert.False(missing.Passed);
        Assert.Contains(DatabaseConnection.SecretIdKey, missing.Message);
        Assert.Contains("quickstart", missing.Message);
        config[DatabaseConnection.SecretIdKey] = "synthetic-reference";
        var present = SetupVerification.CheckDatabaseSetting(config);
        Assert.True(present.Passed);
        Assert.DoesNotContain("synthetic-reference", present.Message);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("read", false)]
    [InlineData("write", true)]
    public void ToolRequiresWriteLevelGatewayAccess(string? access, bool expected) =>
        Assert.Equal(expected, GatewayPolicy.Allows(access, "verify_sailfold_setup"));

    [Fact]
    public async Task MalformedConnectionDoesNotExposeValueOrAbortIndependentChecks()
    {
        const string invalid = "UnsupportedKeyword=synthetic-sensitive-value";
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    [DatabaseConnection.ConnectionStringKey] = invalid,
                }
            )
            .Build();
        await using var provider = BuildVerifyServices(invalid, configuration);
        var verification = new SetupVerification(
            configuration,
            new GatewayOptions(),
            [new("gateway", "v0.0.0-test")],
            provider
        );
        var checks = await verification.CheckAsync();
        Assert.Contains(checks, c => c.Check == "gateway build" && c.Passed);
        var migrations = checks.Where(c => c.Check.EndsWith("migrations")).ToArray();
        Assert.Equal(8, migrations.Length);
        Assert.All(migrations, c =>
        {
            Assert.False(c.Passed);
            Assert.Contains("unsupported setting or malformed value", c.Message);
        });
        Assert.DoesNotContain("synthetic-sensitive-value", SetupVerification.FormatReport(checks));
    }

    [DbFact]
    public async Task VerifyHostServicesReadEverySchema()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    [DatabaseConnection.ConnectionStringKey] = fixture.ConnectionString,
                    ["Sailfold:Documents:Root"] = fixture.DocumentRoot,
                }
            )
            .Build();
        await using var provider = BuildVerifyServices(fixture.ConnectionString, configuration);
        var checks = await new SetupVerification(
            configuration,
            new GatewayOptions(),
            [],
            provider
        ).CheckAsync();
        var migrations = checks.Where(c => c.Check.EndsWith("migrations")).ToArray();
        Assert.Equal(8, migrations.Length);
        Assert.All(migrations, c => Assert.True(c.Passed, c.Check + ": " + c.Message));
    }

    // The registration Program.cs gives --verify-setup, validated as a Development host would validate it.
    private static ServiceProvider BuildVerifyServices(
        string connectionString,
        IConfiguration configuration
    ) =>
        new ServiceCollection()
            .AddLogging()
            .AddSetupVerificationData(connectionString, configuration)
            .BuildServiceProvider(
                new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true }
            );

    [DbFact]
    public async Task UnlinkedGatewayLoginIsReportedWithoutReturningIdentity()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    [DatabaseConnection.ConnectionStringKey] = "synthetic-placeholder",
                    ["Sailfold:Documents:Root"] = fixture.DocumentRoot,
                }
            )
            .Build();
        var options = new GatewayOptions
        {
            Users = [new GatewayUser { Subject = "synthetic-unlinked-identity", Access = "write" }],
        };
        var report = await new SetupVerification(
            config,
            options,
            [new ComponentVersion("gateway", "v0.0.0-test")],
            fixture.Services!
        ).VerifyAsync();
        Assert.Contains("missing a login link", report);
        Assert.Contains("All migrations for this build are applied", report);
        Assert.DoesNotContain("synthetic-unlinked-identity", report);
        Assert.DoesNotContain("synthetic-placeholder", report);
    }

    [DbFact]
    public async Task GuardianManagedChildWithoutLoginDoesNotFailConfiguredLoginCheck()
    {
        var guardian = fixture.NewPerson();
        await using (var db = fixture.Core())
        {
            var child = new Sailfold.Data.DataSubject
            {
                Kind = Sailfold.Data.DataSubjectKind.Person,
                DisplayName = $"Synthetic dependent {Guid.NewGuid():N}",
            };
            db.DataSubjects.Add(child);
            db.Set<Sailfold.Data.Guardianship>()
                .Add(
                    new()
                    {
                        GuardianId = guardian.Id,
                        ChildId = child.Id,
                        StartsOn = TimeProvider.System.Today(),
                    }
                );
            await db.SaveChangesAsync();
        }
        var options = new GatewayOptions
        {
            Users = [new GatewayUser { Subject = guardian.Login, Access = "write" }],
        };
        var report = await new SetupVerification(
            new ConfigurationBuilder().Build(),
            options,
            [],
            fixture.Services!
        ).VerifyAsync();
        using var json = System.Text.Json.JsonDocument.Parse(report);
        var links = Assert.Single(json.RootElement.EnumerateArray(), check =>
            check.GetProperty("check").GetString() == "Person login links"
        );
        Assert.True(links.GetProperty("passed").GetBoolean());
        Assert.DoesNotContain(guardian.Login, report);
    }
}
