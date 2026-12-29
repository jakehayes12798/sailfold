namespace Sailfold.Core.Text;

/// <summary>Builds <c>LIKE</c> and <c>ILIKE</c> patterns from text a person typed.</summary>
public static class SqlLike
{
    /// <summary>
    /// A pattern that matches any value containing the text literally. <c>%</c>, <c>_</c> and <c>\</c> are escaped with a backslash,
    /// PostgreSQL's default escape character.
    /// </summary>
    /// <param name="text">The text to look for.</param>
    /// <returns>The pattern.</returns>
    public static string Contains(string text) =>
        $"%{text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")}%";
}
