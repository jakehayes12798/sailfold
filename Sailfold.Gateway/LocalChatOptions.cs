using System.Globalization;

namespace Sailfold.Gateway;

/// <summary>Where the local chat model is and how it is run, from <c>GuardianEye:LocalChat</c>.</summary>
/// <param name="Endpoint">The model server's base address, always on this computer.</param>
/// <param name="Model">The model's name on that server.</param>
/// <param name="ContextLength">The context window, in tokens, the server is told to use.</param>
/// <param name="Timeout">How long one question may take, over every model and tool step.</param>
/// <param name="Think">Whether the model reasons before it answers.</param>
internal sealed record LocalChatOptions(
    Uri Endpoint,
    string Model,
    int ContextLength,
    TimeSpan Timeout,
    bool Think
)
{
    /// <summary>The configuration section.</summary>
    internal const string Section = "GuardianEye:LocalChat";

    // The offered tools alone take about 7,000 tokens, so a smaller window would silently cut the prompt.
    internal const int MinContextLength = 12288;
    internal const int MaxContextLength = 262144;
    internal const int DefaultContextLength = 16384;
    internal const int DefaultTimeoutSeconds = 120;
    internal const int MaxTimeoutSeconds = 600;

    /// <summary>Reads the settings.</summary>
    /// <param name="configuration">The Gateway configuration.</param>
    /// <returns>The settings, or <see langword="null"/> when neither an address nor a model is set, which leaves chat off.</returns>
    /// <exception cref="InvalidOperationException">A setting is missing or wrong. The message names it and how to fix it.</exception>
    internal static LocalChatOptions? Load(IConfiguration configuration)
    {
        var settings = configuration.GetSection(Section);
        var address = settings["Endpoint"]?.Trim();
        var model = settings["Model"]?.Trim();
        if (string.IsNullOrEmpty(address) && string.IsNullOrEmpty(model))
            return null;

        // Household records go to this address, so anything that is not this computer is refused.
        if (
            !Uri.TryCreate(address, UriKind.Absolute, out var endpoint)
            || (endpoint.Scheme != Uri.UriSchemeHttp && endpoint.Scheme != Uri.UriSchemeHttps)
            || !endpoint.IsLoopback
            || endpoint.UserInfo.Length > 0
            || endpoint.Query.Length > 0
            || endpoint.Fragment.Length > 0
            || endpoint.AbsolutePath != "/"
        )
            throw new InvalidOperationException(
                $"{Section}:Endpoint must be a model server on this computer, because household records are sent to it. Set it to an address such as http://127.0.0.1:11434 (localhost, 127.0.0.1 or [::1], with no path, sign-in or query), then restart the Gateway."
            );
        if (string.IsNullOrEmpty(model) || model.Length > 120 || model.Any(char.IsControl))
            throw new InvalidOperationException(
                $"Set {Section}:Model to the name of a model the server has, as 'ollama list' shows it, then restart the Gateway."
            );

        // Ollama serves its hosted "cloud" models through the same local address, so the name is checked too.
        var tag = model[(model.LastIndexOf(':') + 1)..];
        if (tag.Equals("cloud", StringComparison.OrdinalIgnoreCase) || tag.EndsWith("-cloud", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(CloudModel(model));

        return new LocalChatOptions(
            endpoint,
            model,
            Number(settings, "ContextLength", DefaultContextLength, MinContextLength, MaxContextLength),
            TimeSpan.FromSeconds(Number(settings, "TimeoutSeconds", DefaultTimeoutSeconds, 5, MaxTimeoutSeconds)),
            Flag(settings, "Think", true)
        );
    }

    /// <summary>Why a model that runs elsewhere is refused.</summary>
    /// <param name="model">The model's name.</param>
    /// <returns>The message.</returns>
    internal static string CloudModel(string model) =>
        $"{Section}:Model is '{model}', which Ollama runs on its hosted service, so household records would leave this computer. Set it to a downloaded model such as qwen3.5:4b, then restart the Gateway.";

    private static int Number(IConfigurationSection settings, string key, int fallback, int min, int max)
    {
        var text = settings[key]?.Trim();
        if (string.IsNullOrEmpty(text))
            return fallback;
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            && value >= min
            && value <= max
            ? value
            : throw new InvalidOperationException(
                $"{Section}:{key} must be a whole number from {min} to {max}. Correct it or remove it to use {fallback}, then restart the Gateway."
            );
    }

    private static bool Flag(IConfigurationSection settings, string key, bool fallback)
    {
        var text = settings[key]?.Trim();
        if (string.IsNullOrEmpty(text))
            return fallback;
        return bool.TryParse(text, out var value)
            ? value
            : throw new InvalidOperationException(
                $"{Section}:{key} must be true or false. Correct it or remove it to use {fallback}, then restart the Gateway."
            );
    }
}
