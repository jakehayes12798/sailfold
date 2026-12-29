using Microsoft.Extensions.Configuration;
using Sailfold.Core.Import;

namespace Sailfold.Tests;

/// <summary>Settings left under the old product name must not silently turn a protection off.</summary>
public sealed class RetiredSettingTests
{
    [Fact]
    public void An_encryption_key_named_only_by_the_old_setting_stops_the_start()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?> { ["GuardianEye:Documents:EncryptionKeySecretId"] = "synthetic-secret-id" }
            )
            .Build();

        var error = Assert.Throws<InvalidOperationException>(() => DocumentFiles.FromConfiguration(configuration));

        Assert.Contains("Sailfold:Documents:EncryptionKeySecretId", error.Message);
        Assert.Contains("docs/rename-to-sailfold.md", error.Message);
        Assert.DoesNotContain("synthetic-secret-id", error.Message);
    }

    [Fact]
    public void A_host_with_no_encryption_setting_starts_without_encryption() =>
        Assert.False(DocumentFiles.FromConfiguration(new ConfigurationBuilder().Build()).EncryptionEnabled);
}
