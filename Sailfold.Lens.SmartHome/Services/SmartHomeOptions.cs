using Microsoft.Extensions.Configuration;

namespace Sailfold.Lens.SmartHome.Services;

/// <summary>Operator settings for the Smart Home Lens, read from <c>GuardianEye:SmartHome</c>. Holds no secret.</summary>
public sealed class SmartHomeOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "GuardianEye:SmartHome";

    /// <summary>The Home Assistant origins the operator approved. Empty means the Lens is off.</summary>
    public IReadOnlyList<string> AllowedOrigins { get; init; } = [];

    /// <summary>The issuer-qualified login that may connect the hub and choose entities.</summary>
    public string Owner { get; init; } = "";

    /// <summary>The Secrets Manager project the access token is stored in.</summary>
    public string TokenProjectId { get; init; } = "";

    /// <summary>The gateway's public address, used to build the connect link.</summary>
    public string PublicUrl { get; init; } = "http://127.0.0.1:5180";

    /// <summary>How often the hub is read.</summary>
    public TimeSpan SyncInterval { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>Whether the operator turned the Lens on.</summary>
    public bool Enabled => AllowedOrigins.Count > 0;

    /// <summary>Reads and checks the settings. No approved origin means the Lens is off and nothing else is required.</summary>
    /// <param name="config">The application configuration.</param>
    /// <returns>The settings.</returns>
    /// <exception cref="InvalidOperationException">A setting is missing or invalid; the message names it and what to set.</exception>
    public static SmartHomeOptions From(IConfiguration config)
    {
        var section = config.GetSection(Section);
        var origins = section
            .GetSection("AllowedOrigins")
            .GetChildren()
            .Select(c => c.Value)
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v =>
            {
                try
                {
                    return HomeAssistantAddress.NormalizeOrigin(v!);
                }
                catch (ArgumentException ex)
                {
                    throw new InvalidOperationException(
                        $"{Section}:AllowedOrigins has an invalid entry. {ex.Message}",
                        ex
                    );
                }
            })
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (origins.Length == 0)
            return new SmartHomeOptions();

        string Required(string name, string what) =>
            section[name] is { } value && !string.IsNullOrWhiteSpace(value)
                ? value.Trim()
                : throw new InvalidOperationException(
                    $"{Section}:{name} is not set, but {Section}:AllowedOrigins is. Set it to {what} (docs/smart-home.md), or remove the allowed origins to turn the Smart Home Lens off."
                );

        var minutes = 5;
        if (
            section["SyncMinutes"] is { } text
            && !string.IsNullOrWhiteSpace(text)
            && (!int.TryParse(text, out minutes) || minutes is < 1 or > 1440)
        )
            throw new InvalidOperationException(
                $"{Section}:SyncMinutes is '{text}'. Set it to a whole number of minutes from 1 to 1440, or remove it to use 5."
            );
        return new SmartHomeOptions
        {
            AllowedOrigins = origins,
            Owner = Required("Owner", "the issuer-qualified login of the household owner"),
            TokenProjectId = Required("TokenProjectId", "the gateway's Secrets Manager project id"),
            PublicUrl = config["Gateway:PublicUrl"] ?? "http://127.0.0.1:5180",
            SyncInterval = TimeSpan.FromMinutes(minutes),
        };
    }
}
