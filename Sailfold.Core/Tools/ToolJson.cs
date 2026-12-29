using System.Text.Json;

namespace Sailfold.Core.Tools;

/// <summary>The serializer options shared by every MCP tool reply.</summary>
public static class ToolJson
{
    /// <summary>Compact JSON with camelCase property names. Every tool reply is written with these.</summary>
    public static JsonSerializerOptions Options => JsonSerializerOptions.Web;
}
