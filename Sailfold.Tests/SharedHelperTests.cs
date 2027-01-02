using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Sailfold.Core.Configuration;
using Sailfold.Core.Import;
using Sailfold.Core.Text;
using Sailfold.Data;
using Sailfold.Gateway;

namespace Sailfold.Tests;

/// <summary>The shared helpers, and the Secrets Manager configuration provider against a fake <c>bws</c>. Values are synthetic.</summary>
public class SharedHelperTests
{
    private const string Id = "00000000-0000-0000-0000-000000000001";

    private static (IConfigurationRoot Config, List<string> Reports, List<string[]> Calls) Load(
        Func<CancellationToken, Task<(int, string, string)>> bws,
        string? fallback = null,
        TimeSpan? timeout = null
    )
    {
        var reports = new List<string>();
        var calls = new List<string[]>();
        var provider = new SecretsManagerConfigurationProvider(
            [new SecretMapping(Id, "Some:Key")],
            (args, ct) =>
            {
                calls.Add(args);
                return bws(ct);
            },
            reports.Add,
            timeout
        );
        var builder = new ConfigurationBuilder();
        builder.AddInMemoryCollection(new Dictionary<string, string?> { ["Some:Key"] = fallback });
        builder.Add(new Source(provider));
        return (builder.Build(), reports, calls);
    }

    private sealed class Source(IConfigurationProvider provider) : IConfigurationSource
    {
        public IConfigurationProvider Build(IConfigurationBuilder builder) => provider;
    }

    private static Func<CancellationToken, Task<(int, string, string)>> Reply(int exit, string output, string error = "") =>
        _ => Task.FromResult((exit, output, error));

    [Fact]
    public void The_value_is_put_under_the_mapped_key()
    {
        var (config, reports, calls) = Load(Reply(0, """{"value":"synthetic-value"}"""));

        Assert.Equal("synthetic-value", config["Some:Key"]);
        Assert.Equal(["secret", "get", Id], Assert.Single(calls));
        Assert.Empty(reports);
    }

    [Theory]
    [InlineData(1, "", "synthetic bws refusal", "exited with code 1: synthetic bws refusal")]
    [InlineData(0, "{}", "", "held no value")]
    [InlineData(0, """{"value":""}""", "", "held no value")]
    [InlineData(0, "synthetic-secret not json", "", "not the JSON expected")]
    public void An_unreadable_secret_keeps_the_fallback_and_reports_the_cause(int exit, string output, string error, string cause)
    {
        var (config, reports, _) = Load(Reply(exit, output, error), fallback: "from-user-secrets");

        Assert.Equal("from-user-secrets", config["Some:Key"]);
        var report = Assert.Single(reports);
        Assert.Contains(Id, report);
        Assert.Contains(cause, report);
        Assert.Contains("BWS_ACCESS_TOKEN", report);
        Assert.DoesNotContain("synthetic-secret", report);
    }

    [Fact]
    public void A_cli_that_cannot_start_is_reported()
    {
        var (config, reports, _) = Load(_ => throw new System.ComponentModel.Win32Exception("synthetic: not found"));

        Assert.Null(config["Some:Key"]);
        Assert.Contains("could not be run", Assert.Single(reports));
    }

    [Fact]
    public void A_call_that_never_finishes_is_stopped()
    {
        var (config, reports, _) = Load(
            async ct =>
            {
                await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
                return (0, "", "");
            },
            timeout: TimeSpan.FromMilliseconds(50)
        );

        Assert.Null(config["Some:Key"]);
        Assert.Contains("did not finish within", Assert.Single(reports));
    }

    [Theory]
    [InlineData("plain", "%plain%")]
    [InlineData(@"50%_off\", @"%50\%\_off\\%")]
    public void A_like_pattern_matches_the_text_literally(string text, string pattern) =>
        Assert.Equal(pattern, SqlLike.Contains(text));

    [Fact]
    public void Configured_folders_win_over_the_defaults()
    {
        var empty = new ConfigurationBuilder().Build();
        var set = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [DocumentFiles.RootKey] = "documents",
                [AttachmentStore.RootKey] = "attachments",
            })
            .Build();

        Assert.Equal(DocumentFiles.DefaultRoot, DocumentFiles.RootFrom(empty));
        Assert.Equal(AttachmentStore.DefaultRoot, AttachmentStore.RootFrom(empty));
        Assert.Equal("documents", DocumentFiles.RootFrom(set));
        Assert.Equal("attachments", AttachmentStore.RootFrom(set));
    }

    [Fact]
    public void A_one_use_link_page_is_not_cached_and_sends_no_referrer()
    {
        var context = new DefaultHttpContext();

        SmallPage.NoStoreAndNoReferrer(context);

        Assert.Equal("no-store", context.Response.Headers.CacheControl);
        Assert.Equal("no-referrer", context.Response.Headers["Referrer-Policy"]);
    }
}
