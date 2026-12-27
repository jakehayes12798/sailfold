using Sailfold.Core.Tools;

namespace Sailfold.Data;

/// <summary>Checks an address a person or another app gave before it is stored and later opened as a link.</summary>
public static class WebAddress
{
    /// <summary>Returns a plain http or https address, or null when none was given. The messages never repeat the address: it can carry a password or a token.</summary>
    /// <param name="url">The text given.</param>
    /// <param name="what">What the address is called in a refusal, such as <c>service address</c>.</param>
    /// <param name="maximumLength">The longest address accepted.</param>
    /// <returns>The normalized address, or null.</returns>
    /// <exception cref="ToolException">The text is not a usable web address.</exception>
    public static string? Normalize(string? url, string what, int maximumLength)
    {
        var text = url?.Trim() ?? "";
        if (text.Length == 0)
            return null;
        const string next = "Enter the full address, such as https://apps.example.test/recipes.";
        if (text.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
            throw new ToolException($"The {what} contains a space or line break. {next}");
        if (
            !(text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || text.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            || !Uri.TryCreate(text, UriKind.Absolute, out var address)
            || address.Host.Length == 0
        )
            throw new ToolException($"The {what} is not a full http or https address. {next}");
        if (address.UserInfo.Length > 0)
            throw new ToolException(
                $"The {what} includes a user name or password, which is not stored. Remove the part before '@' and sign in inside the service. {next}"
            );
        if (address.AbsoluteUri.Length > maximumLength)
            throw new ToolException($"The {what} is longer than {maximumLength} characters. Enter a shorter address to the same service.");
        return address.AbsoluteUri;
    }
}
