using Sailfold.Core.Configuration;
using Sailfold.Core.Import;
using Sailfold.Data;
using Microsoft.Extensions.Configuration;

namespace Sailfold.Tests;

/// <summary>How every Lens and the gateway find the shared database connection string. Fixtures are synthetic.</summary>
public class DatabaseConnectionTests
{
    private static IConfiguration Config(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(v => v.Key, v => (string?)v.Value))
            .Build();

    [Fact]
    public void An_explicit_connection_string_wins_and_the_vault_is_not_asked()
    {
        var config = Config(
            (DatabaseConnection.ConnectionStringKey, "Host=svc;Database=d"),
            (DatabaseConnection.SecretIdKey, "an-id")
        );

        var result = DatabaseConnection.Resolve(config, "Proj", _ =>
            throw new InvalidOperationException("vault must not be read")
        );

        Assert.Equal("Host=svc;Database=d", result);
    }

    [Fact]
    public void Without_an_explicit_string_the_vault_secret_is_read_by_id()
    {
        string? asked = null;
        var config = Config((DatabaseConnection.SecretIdKey, "secret-123"));

        var result = DatabaseConnection.Resolve(config, "Proj", id =>
        {
            asked = id;
            return ("Host=vault;Database=d", null);
        });

        Assert.Equal("secret-123", asked);
        Assert.Equal("Host=vault;Database=d", result);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void A_missing_secret_id_names_the_key_and_the_project(string? id)
    {
        var config = id is null ? Config() : Config((DatabaseConnection.SecretIdKey, id));

        var ex = Assert.Throws<InvalidOperationException>(() =>
            DatabaseConnection.Resolve(config, "Sailfold.Lens.Pets", _ => ("unused", null))
        );

        Assert.Contains(DatabaseConnection.SecretIdKey, ex.Message);
        Assert.Contains("Sailfold.Lens.Pets", ex.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void An_unreadable_secret_fails_with_a_clear_message_that_holds_only_the_id(
        string? value
    )
    {
        var config = Config((DatabaseConnection.SecretIdKey, "secret-abc"));

        var ex = Assert.Throws<InvalidOperationException>(() =>
            DatabaseConnection.Resolve(config, "Proj", _ => (value, null))
        );

        Assert.Contains("BWS_ACCESS_TOKEN", ex.Message);
        Assert.Contains("secret-abc", ex.Message);
    }

    [Fact]
    public void An_unreadable_secret_says_why_bws_could_not_read_it()
    {
        var config = Config((DatabaseConnection.SecretIdKey, "secret-abc"));

        var ex = Assert.Throws<InvalidOperationException>(() =>
            DatabaseConnection.Resolve(config, "Proj", FailingRead)
        );

        Assert.Contains("secret-abc", ex.Message);
        Assert.Contains("bws exited with code 7: synthetic cause", ex.Message);
        Assert.Contains("BWS_ACCESS_TOKEN", ex.Message);
    }

    [Fact]
    public void An_unreadable_document_key_says_why_bws_could_not_read_it()
    {
        var config = Config((DocumentFiles.SecretId, "secret-key"));

        var ex = Assert.Throws<InvalidOperationException>(() => DocumentFiles.FromConfiguration(config, FailingRead));

        Assert.Contains(DocumentFiles.SecretId, ex.Message);
        Assert.Contains("secret-key", ex.Message);
        Assert.Contains("bws exited with code 7: synthetic cause", ex.Message);
        Assert.Contains("restart", ex.Message);
    }

    [Fact]
    public void A_document_key_of_the_wrong_shape_is_reported_without_its_value()
    {
        var config = Config((DocumentFiles.SecretId, "secret-key"));

        var ex = Assert.Throws<InvalidOperationException>(() =>
            DocumentFiles.FromConfiguration(config, _ => ("synthetic-not-a-key", null))
        );

        Assert.Contains("not 32 bytes in base64", ex.Message);
        Assert.DoesNotContain("synthetic-not-a-key", ex.Message);
    }

    private static (string? Value, string? Failure) FailingRead(string id) =>
        SecretsManagerConfigurationExtensions.TryReadSecret(
            id,
            (_, _) => Task.FromResult((7, "", "synthetic cause")),
            _ => { }
        );

    [Fact]
    public void The_two_copies_of_the_connection_string_key_agree() =>
        Assert.Equal(DatabaseConfig.ConnectionStringKey, DatabaseConnection.ConnectionStringKey);
}
