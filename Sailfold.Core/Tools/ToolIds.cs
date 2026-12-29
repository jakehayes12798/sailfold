namespace Sailfold.Core.Tools;

/// <summary>Reads record ids passed to tools. Each caller supplies its own exception, so its wording and type stay its own.</summary>
public static class ToolIds
{
    /// <summary>Parses a GUID, or throws the caller's exception.</summary>
    /// <param name="value">The text to parse.</param>
    /// <param name="invalid">Builds the exception that names the argument and the next step.</param>
    /// <returns>The id.</returns>
    /// <exception cref="Exception">Whatever <paramref name="invalid">invalid</paramref> returns, when the text is not a GUID.</exception>
    public static Guid Parse(string? value, Func<Exception> invalid) =>
        Guid.TryParse(value, out var id) ? id : throw invalid();
}
