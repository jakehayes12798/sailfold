using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Serilog;

namespace Sailfold.Core.Configuration;

/// <summary>
/// Identifies one Bitwarden Secrets Manager secret and the configuration key its value should populate.
/// </summary>
/// <param name="SecretId">The secret's id (GUID) in Bitwarden Secrets Manager.</param>
/// <param name="ConfigKey">The configuration key the secret's value is written to.</param>
public record SecretMapping(string SecretId, string ConfigKey);

/// <summary>
/// Supplies configuration values by reading secrets out of Bitwarden Secrets Manager via the <c>bws</c> CLI.
/// </summary>
public class SecretsManagerConfigurationSource(IReadOnlyList<SecretMapping> secrets)
    : IConfigurationSource
{
    /// <inheritdoc/>
    public IConfigurationProvider Build(IConfigurationBuilder builder) =>
        new SecretsManagerConfigurationProvider(secrets);
}

/// <summary>Loads mapped Secrets Manager secrets into configuration.</summary>
/// <remarks>Requires the <c>BWS_ACCESS_TOKEN</c> environment variable to already hold a valid Secrets Manager
/// machine-account access token (see docs/adr/0004-secrets-stay-on-the-host.md); this provider never
/// prompts for or handles that token itself. Any secret this provider can't read (CLI missing, token invalid,
/// secret not found) is left unset, so another configuration source added earlier, such as User Secrets,
/// can still supply a fallback value. Why it could not be read is written to the log and to standard error
/// (never standard output, which a stdio MCP server uses for the protocol).</remarks>
public class SecretsManagerConfigurationProvider : ConfigurationProvider
{
    private readonly IReadOnlyList<SecretMapping> _secrets;
    private readonly Func<string[], CancellationToken, Task<(int ExitCode, string Output, string Error)>> _run;
    private readonly Action<string> _report;
    private readonly TimeSpan _timeout;

    /// <summary>Creates a provider that reads through the real <c>bws</c> CLI.</summary>
    /// <param name="secrets">The secrets to read and the keys to put them under.</param>
    public SecretsManagerConfigurationProvider(IReadOnlyList<SecretMapping> secrets)
        : this(secrets, BwsCli.RunAsync, Report) { }

    internal SecretsManagerConfigurationProvider(
        IReadOnlyList<SecretMapping> secrets,
        Func<string[], CancellationToken, Task<(int ExitCode, string Output, string Error)>> run,
        Action<string> report,
        TimeSpan? timeout = null
    )
    {
        _secrets = secrets;
        _run = run;
        _report = report;
        _timeout = timeout ?? BwsCli.Timeout;
    }

    /// <inheritdoc/>
    public override void Load()
    {
        foreach (var secret in _secrets)
        {
            if (Read(secret.SecretId) is { } value)
                Data[secret.ConfigKey] = value;
        }
    }

    private string? Read(string secretId)
    {
        using var limit = new CancellationTokenSource(_timeout);
        try
        {
            // Configuration loading is synchronous.
            var (exitCode, output, error) = _run(["secret", "get", secretId], limit.Token).GetAwaiter().GetResult();
            if (exitCode != 0)
                return Fail(secretId, $"bws exited with code {exitCode}: {Redact(error.Trim())}");

            // "bws secret get" prints a JSON object with a "value" field, confirmed against a real
            // `bws secret get <id>` run on 2026-12-09 (also: id, organizationId, projectId, key, note,
            // creationDate, revisionDate - all ignored here).
            using var document = JsonDocument.Parse(output);
            return document.RootElement.TryGetProperty("value", out var element) && element.GetString() is { Length: > 0 } value
                ? value
                : Fail(secretId, "the reply held no value");
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested)
        {
            return Fail(secretId, $"bws did not finish within {_timeout.TotalSeconds:0.###} seconds and was stopped");
        }
        catch (JsonException)
        {
            // The parser's message can quote the reply, which holds the secret.
            return Fail(secretId, "the reply was not the JSON expected from bws");
        }
        catch (Exception ex)
        {
            return Fail(secretId, $"bws could not be run ({ex.GetType().Name}: {Redact(ex.Message)})");
        }
    }

    private string? Fail(string secretId, string cause)
    {
        _report(
            $"Secrets Manager item '{secretId}' was not read because {cause}. Check the secret id, BWS_ACCESS_TOKEN, that the bws CLI is on the PATH and the machine account's project access."
        );
        return null;
    }

    private static string Redact(string text) =>
        Environment.GetEnvironmentVariable(BwsAccessToken.EnvironmentVariable) is { Length: > 0 } token
            ? text.Replace(token, "[redacted]", StringComparison.Ordinal)
            : text;

    internal static void Report(string message)
    {
        Log.Warning("{Message}", message);
        Console.Error.WriteLine(message);
    }
}

/// <summary>
/// Extension methods for registering <see cref="SecretsManagerConfigurationSource">SecretsManagerConfigurationSource</see>.
/// </summary>
public static class SecretsManagerConfigurationExtensions
{
    /// <summary>
    /// Adds a configuration source that reads secrets from Bitwarden Secrets Manager.
    /// </summary>
    public static IConfigurationBuilder AddSecretsManager(
        this IConfigurationBuilder builder,
        IReadOnlyList<SecretMapping> secrets
    ) => builder.Add(new SecretsManagerConfigurationSource(secrets));

    /// <summary>Reads one secret's value through the <c>bws</c> CLI.</summary>
    /// <param name="secretId">The secret's id in Bitwarden Secrets Manager.</param>
    /// <param name="tokenSource">
    /// Configuration that may carry the machine-account token (<see cref="BwsAccessToken.Apply">BwsAccessToken.Apply</see>); null leaves
    /// the environment as it is.
    /// </param>
    /// <returns>The value, or null when it could not be read; the cause is logged.</returns>
    public static string? ReadSecret(string secretId, IConfiguration? tokenSource = null) =>
        TryReadSecret(secretId, tokenSource).Value;

    /// <summary>Reads one secret's value and keeps why it could not be read, for a caller that has to say so in its own error.</summary>
    /// <param name="secretId">The secret's id in Bitwarden Secrets Manager.</param>
    /// <param name="tokenSource">Configuration that may carry the machine-account token, as for <see cref="ReadSecret">ReadSecret</see>.</param>
    /// <returns>
    /// The value, or a null value and the logged failure message: the secret id, the cause and what to check. The message never
    /// holds the secret's value or the access token.
    /// </returns>
    public static (string? Value, string? Failure) TryReadSecret(string secretId, IConfiguration? tokenSource = null)
    {
        if (tokenSource is not null)
            BwsAccessToken.Apply(tokenSource);
        return TryReadSecret(secretId, BwsCli.RunAsync, SecretsManagerConfigurationProvider.Report);
    }

    internal static (string? Value, string? Failure) TryReadSecret(
        string secretId,
        Func<string[], CancellationToken, Task<(int ExitCode, string Output, string Error)>> run,
        Action<string> report
    )
    {
        string? failure = null;
        var provider = new SecretsManagerConfigurationProvider(
            [new SecretMapping(secretId, "Secret")],
            run,
            message =>
            {
                failure = message;
                report(message);
            }
        );
        provider.Load();
        return (provider.TryGet("Secret", out var value) ? value : null, failure);
    }
}
