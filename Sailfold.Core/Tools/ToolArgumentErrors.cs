using System.Reflection;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Serilog;

namespace Sailfold.Core.Tools;

/// <summary>
/// Makes argument binding failures readable. The MCP library binds arguments before the tool body runs, so
/// <see cref="ToolErrors">ToolErrors</see> never sees them and the caller would get only "An error occurred invoking". Every
/// MCP server registers <see cref="Filter">Filter</see>.
/// </summary>
public static class ToolArgumentErrors
{
    /// <summary>
    /// A call tool filter that turns a missing or wrongly typed argument into an error result naming the argument, the expected
    /// type and the next step. The supplied value is never repeated or logged. Any other failure passes through unchanged.
    /// </summary>
    public static McpRequestFilter<CallToolRequestParams, CallToolResult> Filter { get; } =
        next =>
            async (context, cancellationToken) =>
            {
                string? problem = null;
                try
                {
                    return await next(context, cancellationToken);
                }
                catch (Exception ex)
                    when (ex is JsonException or ArgumentException or NotSupportedException
                        && context.MatchedPrimitive is McpServerTool tool
                        && (problem = Describe(tool, context.Params?.Arguments)) is not null
                    )
                {
                    Log.Warning("Tool call rejected before it ran. {Problem}", problem);
                    return new CallToolResult
                    {
                        IsError = true,
                        Content = [new TextContentBlock { Text = problem }],
                    };
                }
            };

    // Runs only after a call has failed, so it can never reject a value the library would have accepted. Returns null when
    // every argument binds, which means the failure came from somewhere else.
    private static string? Describe(
        McpServerTool tool,
        IDictionary<string, JsonElement>? arguments
    )
    {
        var method = tool.Metadata.OfType<MethodInfo>().FirstOrDefault();
        var schema = tool.ProtocolTool.InputSchema;
        if (method is null || !schema.TryGetProperty("properties", out var properties))
            return null;
        var required = schema.TryGetProperty("required", out var names)
            ? names.EnumerateArray().Select(name => name.GetString()).ToHashSet()
            : [];
        var name = tool.ProtocolTool.Name;
        foreach (var parameter in method.GetParameters())
        {
            var argument = parameter.Name!;
            // Services and cancellation tokens are not in the schema, so the caller cannot supply them.
            if (!properties.TryGetProperty(argument, out _))
                continue;
            if (arguments is null || !arguments.TryGetValue(argument, out var value))
            {
                if (!required.Contains(argument))
                    continue;
                return $"Invalid argument: {name} requires '{argument}', which was not supplied. Expected {Expected(parameter.ParameterType)}. Next step: call {name} again with '{argument}'.";
            }
            try
            {
                value.Deserialize(parameter.ParameterType, McpJsonUtilities.DefaultOptions);
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                return $"Invalid argument: {name} could not read '{argument}'. Expected {Expected(parameter.ParameterType)}, but received {Received(value)}. Next step: call {name} again with '{argument}' in that form.";
            }
        }
        return null;
    }

    private static string Expected(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(string))
            return "a string";
        if (type == typeof(bool))
            return "true or false";
        if (type == typeof(Guid))
            return "a UUID string such as 00000000-0000-0000-0000-000000000000";
        if (type == typeof(DateOnly))
            return "a date string in yyyy-MM-dd form";
        if (type == typeof(DateTime) || type == typeof(DateTimeOffset))
            return "an ISO 8601 date and time string";
        if (type.IsEnum)
            return "one of " + string.Join(", ", Enum.GetNames(type));
        if (type == typeof(int) || type == typeof(long) || type == typeof(short))
            return "a whole number";
        if (type == typeof(decimal) || type == typeof(double) || type == typeof(float))
            return "a number";
        var item = type.IsArray
            ? type.GetElementType()
            : type.GetInterfaces()
                .Append(type)
                .FirstOrDefault(i =>
                    i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>)
                )
                ?.GetGenericArguments()[0];
        if (item is { IsGenericType: true } && item.GetGenericTypeDefinition() == typeof(KeyValuePair<,>))
            return "an object";
        return item is null ? "an object" : $"an array where each item is {Expected(item)}";
    }

    private static string Received(JsonElement value) =>
        value.ValueKind switch
        {
            JsonValueKind.String => "a string",
            JsonValueKind.Number => "a number",
            JsonValueKind.True or JsonValueKind.False => "true or false",
            JsonValueKind.Array => "an array",
            JsonValueKind.Object => "an object",
            _ => "null",
        };
}
