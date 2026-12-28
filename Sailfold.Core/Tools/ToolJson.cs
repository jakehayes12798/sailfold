using System.Text.Json;

namespace Sailfold.Core.Tools;

/// <summary>The serializer options shared by MCP tool replies. Both write compact JSON.</summary>
public static class ToolJson
{
    /// <summary>camelCase property names. Use this for every new tool.</summary>
    public static JsonSerializerOptions Options => JsonSerializerOptions.Web;

    /// <summary>
    /// Property names as declared in code. Only for the replies that already use them (Pets and Bills),
    /// because installed web and mobile clients read those names. Do not use it for a new tool.
    /// </summary>
    public static JsonSerializerOptions DeclaredNames { get; } = new();
}
