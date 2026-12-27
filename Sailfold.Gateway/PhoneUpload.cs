using System.Security.Claims;
using System.Text.Json;
using Sailfold.Core.Auditing;
using Sailfold.Core.Tools;
using Sailfold.Lens.Health.Services;
using Sailfold.Lens.Wellness.Services;
using Microsoft.AspNetCore.Http.Features;

namespace Sailfold.Gateway;

/// <summary>The checks and error replies shared by the JSON uploads a signed-in phone sends.</summary>
internal static class PhoneUpload
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        MaxDepth = 12,
    };

    /// <summary>The name used in messages for an upload route, or null when the route is not a phone upload.</summary>
    /// <param name="route">The rate-limit route name.</param>
    /// <returns>The name, or null.</returns>
    internal static string? Noun(string? route) =>
        route switch
        {
            HealthConnectImporter.ImportName => "Health Connect",
            UsageImporter.ImportName => "App usage",
            _ => null,
        };

    /// <summary>A Problem Details error reply.</summary>
    /// <param name="status">The HTTP status.</param>
    /// <param name="message">What failed and what to do next.</param>
    /// <param name="code">A code from <see cref="ProblemCodes">ProblemCodes</see>; the status's own code when null.</param>
    /// <returns>The result.</returns>
    internal static IResult Error(int status, string message, string? code = null) =>
        ApiProblem.Result(status, message, code);

    /// <summary>
    /// Requires HTTPS, a native session, write access and a bounded JSON body, then stores the batch under the caller's audit
    /// identity.
    /// </summary>
    /// <typeparam name="T">The batch type.</typeparam>
    /// <param name="http">The request.</param>
    /// <param name="noun">The upload's name in messages.</param>
    /// <param name="maximumBytes">The body limit.</param>
    /// <param name="import">Stores the batch for the session's person and returns the receipt.</param>
    /// <returns>The receipt, or an error reply.</returns>
    internal static async Task<IResult> ImportAsync<T>(
        HttpContext http,
        string noun,
        int maximumBytes,
        Func<MobileSession, T, CancellationToken, Task<object>> import
    )
        where T : class
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!http.Request.IsHttps)
            return Error(
                400,
                $"The {noun} upload requires HTTPS. Check the gateway URL and reconnect before retrying.",
                ProblemCodes.HttpsRequired
            );
        if (http.Features.Get<MobileSession>() is not { } session)
            return Error(
                401,
                $"The {noun} upload requires an active native session. Sign in again on the phone and retry."
            );
        if (GatewayPolicy.AccessOf(http.User) != "write")
            return Error(
                403,
                "This account or token has read-only gateway access. Ask the household administrator to enable write access, then sign in again."
            );
        if (!http.Request.HasJsonContentType())
            return Error(
                415,
                $"{noun} requires a JSON request body. Send the summaries with Content-Type application/json and retry."
            );
        var tooLarge =
            $"The {noun} request exceeds the {maximumBytes}-byte body limit. Split the batch into smaller requests and retry.";
        if (http.Request.ContentLength > maximumBytes)
            return Error(413, tooLarge);
        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } maxSize)
            maxSize.MaxRequestBodySize = maximumBytes;
        try
        {
            var batch = await JsonSerializer.DeserializeAsync<T>(
                http.Request.Body,
                Json,
                http.RequestAborted
            );
            if (batch is null)
                return Error(
                    400,
                    $"The {noun} request body is null. Send a JSON batch containing summarized observations."
                );
            using var audit = AuditContext.Begin(
                $"{http.User.FindFirstValue("iss")}|{http.User.FindFirstValue("sub")}",
                "remote",
                http.TraceIdentifier
            );
            return Results.Ok(await import(session, batch, http.RequestAborted));
        }
        catch (JsonException)
        {
            return Error(
                400,
                $"The {noun} payload is malformed or contains an unknown field. Check the batch schema and send only supported summary fields."
            );
        }
        catch (BadHttpRequestException e)
            when (e.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return Error(413, tooLarge);
        }
        catch (UnauthorizedAccessException e)
        {
            return Error(403, e.Message);
        }
        catch (ToolException e)
        {
            return Error(400, e.Message);
        }
    }
}
