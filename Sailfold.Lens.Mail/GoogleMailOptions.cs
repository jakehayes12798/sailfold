using Microsoft.Extensions.Configuration;

namespace Sailfold.Lens.Mail;

/// <summary>Settings for connecting Google mailboxes, read from <c>GuardianEye:Google</c>.</summary>
public sealed class GoogleMailOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "GuardianEye:Google";

    /// <summary>Secrets Manager id of the OAuth web client's client id.</summary>
    public string? ClientIdSecretId { get; set; }

    /// <summary>Secrets Manager id of the OAuth web client's client secret.</summary>
    public string? ClientSecretId { get; set; }

    /// <summary>The https address registered on the OAuth client, ending in <c>/google/callback</c>.</summary>
    public string? RedirectUri { get; set; }

    /// <summary>The Secrets Manager project refresh tokens are stored in.</summary>
    public string? TokenProjectId { get; set; }

    /// <summary>True when everything needed to connect and read a mailbox is set.</summary>
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ClientIdSecretId)
        && !string.IsNullOrWhiteSpace(ClientSecretId)
        && !string.IsNullOrWhiteSpace(TokenProjectId)
        && Uri.TryCreate(RedirectUri, UriKind.Absolute, out var u)
        && u.Scheme == Uri.UriSchemeHttps;

    /// <summary>Reads the settings.</summary>
    /// <param name="config">The application's configuration.</param>
    /// <returns>The settings, which may be incomplete.</returns>
    public static GoogleMailOptions From(IConfiguration config)
    {
        var options = new GoogleMailOptions();
        config.GetSection(Section).Bind(options);
        return options;
    }
}
