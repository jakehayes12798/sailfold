using Microsoft.Extensions.Configuration;

namespace Sailfold.Core;

/// <summary>The one way a Lens reads the Gateway's public address, which it needs to build links a person can open.</summary>
public static class GatewayAddress
{
    /// <summary>The setting that holds the public address.</summary>
    public const string Key = "Gateway:PublicUrl";

    /// <summary>The loopback address the Gateway listens on by default, used only for local development and tests.</summary>
    public const string Local = "http://127.0.0.1:5180";

    /// <summary>Reads the public address.</summary>
    /// <param name="config">The application configuration.</param>
    /// <returns>The configured address, or <see cref="Local">Local</see> in development or when no environment is named.</returns>
    /// <exception cref="InvalidOperationException">The setting is missing in an environment other than Development.</exception>
    public static string PublicUrl(IConfiguration config)
    {
        if (config[Key] is { } url && !string.IsNullOrWhiteSpace(url))
            return url;
        var environment = config["environment"];
        if (
            string.IsNullOrWhiteSpace(environment)
            || string.Equals(environment, "Development", StringComparison.OrdinalIgnoreCase)
        )
            return Local;
        throw new InvalidOperationException(
            $"{Key} is not set in the {environment} environment, so links sent to the household would point at this computer. Set {Key} to the public HTTPS address of the Gateway (docs/configuration.md) and restart."
        );
    }
}
