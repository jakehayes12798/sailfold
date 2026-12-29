using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Net.Http.Headers;
using Serilog;

namespace Sailfold.Gateway;

/// <summary>
/// The Gateway's registry of JSON API error codes. A code is a machine contract that clients may branch on: never rename or
/// reuse one, and list every new one in <c>docs/standards/http-api-guidelines.md</c>.
/// </summary>
internal static class ProblemCodes
{
    /// <summary>A value in the request is invalid.</summary>
    public const string ValidationFailed = "validation_failed";
    /// <summary>The request must use HTTPS.</summary>
    public const string HttpsRequired = "https_required";
    /// <summary>The caller is not signed in.</summary>
    public const string AuthenticationRequired = "authentication_required";
    /// <summary>The caller may not do this.</summary>
    public const string AccessDenied = "access_denied";
    /// <summary>The cross-site request check failed.</summary>
    public const string CsrfRejected = "csrf_rejected";
    /// <summary>The resource does not exist.</summary>
    public const string NotFound = "not_found";
    /// <summary>The HTTP method is not supported here.</summary>
    public const string MethodNotAllowed = "method_not_allowed";
    /// <summary>The request conflicts with the current state.</summary>
    public const string Conflict = "conflict";
    /// <summary>The request body is too large.</summary>
    public const string PayloadTooLarge = "payload_too_large";
    /// <summary>The request's media type is not supported.</summary>
    public const string UnsupportedMediaType = "unsupported_media_type";
    /// <summary>Too many requests were made.</summary>
    public const string RateLimited = "rate_limited";
    /// <summary>The request was rejected for a reason no other code covers.</summary>
    public const string RequestRejected = "request_rejected";
    /// <summary>The server failed unexpectedly.</summary>
    public const string InternalError = "internal_error";
    /// <summary>The feature is not set up.</summary>
    public const string NotConfigured = "not_configured";
    /// <summary>A service the request needs is unavailable.</summary>
    public const string ServiceUnavailable = "service_unavailable";

    /// <summary>Every code with its problem type's URI slug and title.</summary>
    internal static readonly IReadOnlyDictionary<string, (string Slug, string Title)> All = new Dictionary<
        string,
        (string, string)
    >
    {
        [ValidationFailed] = ("validation-error", "Request validation failed"),
        [HttpsRequired] = ("https-required", "HTTPS is required"),
        [AuthenticationRequired] = ("authentication-required", "Sign-in is required"),
        [AccessDenied] = ("access-denied", "Access denied"),
        [CsrfRejected] = ("csrf-rejected", "Browser request refused"),
        [NotFound] = ("not-found", "Not found"),
        [MethodNotAllowed] = ("method-not-allowed", "Method not allowed"),
        [Conflict] = ("conflict", "Request conflicts with current state"),
        [PayloadTooLarge] = ("payload-too-large", "Request is too large"),
        [UnsupportedMediaType] = ("unsupported-media-type", "Unsupported content type"),
        [RateLimited] = ("rate-limited", "Too many requests"),
        [RequestRejected] = ("request-rejected", "Request rejected"),
        [InternalError] = ("internal-error", "The Gateway failed"),
        [NotConfigured] = ("not-configured", "Feature is not set up"),
        [ServiceUnavailable] = ("service-unavailable", "Service unavailable"),
    };

    /// <summary>The code of an error that names none.</summary>
    /// <param name="status">The HTTP status.</param>
    /// <returns>The code.</returns>
    internal static string For(int status) =>
        status switch
        {
            400 => ValidationFailed,
            401 => AuthenticationRequired,
            403 => AccessDenied,
            404 => NotFound,
            405 => MethodNotAllowed,
            409 => Conflict,
            413 => PayloadTooLarge,
            415 => UnsupportedMediaType,
            429 => RateLimited,
            503 => ServiceUnavailable,
            < 500 => RequestRejected,
            _ => InternalError,
        };
}

/// <summary>An RFC 9457 Problem Details body with Sailfold's extensions.</summary>
/// <param name="Type">The stable problem type URI.</param>
/// <param name="Title">The problem type's summary.</param>
/// <param name="Status">The HTTP status.</param>
/// <param name="Detail">The cause of this occurrence and the next step.</param>
/// <param name="Instance">This occurrence: the request path of a matched route, otherwise a URN of the request.</param>
/// <param name="Code">The stable error code.</param>
/// <param name="CorrelationId">The request's correlation identifier.</param>
/// <param name="Error">A copy of <paramref name="Detail"/>, which app builds released before Problem Details read.</param>
internal sealed record ProblemBody(
    string Type,
    string Title,
    int Status,
    string Detail,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Instance,
    string Code,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CorrelationId,
    string Error
);

/// <summary>
/// The one error format of the Gateway's JSON endpoints. The MCP endpoint, browser pages, OAuth callbacks, provider webhooks and
/// health checks keep their own replies.
/// </summary>
internal static class ApiProblem
{
    /// <summary>The response header carrying the correlation identifier, on every JSON API response.</summary>
    internal const string CorrelationHeader = "Sailfold-Correlation-Id";

    /// <summary>The content type of an error reply.</summary>
    internal const string ContentType = "application/problem+json";

    private const string CorrelationItem = "Sailfold.CorrelationId";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Whether a request path belongs to the JSON API, including paths under it that no route matches.</summary>
    /// <param name="path">The request path.</param>
    /// <returns>True when errors on this path are Problem Details.</returns>
    internal static bool IsJsonApi(PathString path) =>
        path.StartsWithSegments(ApiRoutes.Prefix)
        || path.StartsWithSegments("/attachments")
        || path.StartsWithSegments("/health/connect")
        || path.StartsWithSegments("/wellness/usage")
        || path.StartsWithSegments("/mobile")
        || path.StartsWithSegments("/pet-care/read")
        || (
            path.StartsWithSegments("/web")
            && !path.StartsWithSegments("/web/signin")
            && !path.StartsWithSegments(WebSignIn.CallbackPath)
        );

    /// <summary>An error reply for an endpoint to return.</summary>
    /// <param name="status">The HTTP status.</param>
    /// <param name="detail">What failed and what to do next. It reaches the caller, so it holds no secret or personal data.</param>
    /// <param name="code">A code from <see cref="ProblemCodes">ProblemCodes</see>; the status's own code when null.</param>
    /// <returns>The result.</returns>
    internal static IResult Result(int status, string detail, string? code = null) =>
        new ProblemResult(Body(status, detail, code));

    /// <summary>Writes an error reply from middleware.</summary>
    /// <param name="context">A request whose response has not started.</param>
    /// <param name="status">The HTTP status.</param>
    /// <param name="detail">What failed and what to do next; a general explanation of the status when null.</param>
    /// <param name="code">A code from <see cref="ProblemCodes">ProblemCodes</see>; the status's own code when null.</param>
    /// <returns>The write.</returns>
    internal static Task WriteAsync(
        HttpContext context,
        int status,
        string? detail = null,
        string? code = null
    ) => WriteAsync(context, Body(status, detail ?? DefaultDetail(status), code));

    /// <summary>
    /// Gives every JSON API request a correlation identifier, and turns an error that has no body (authorization, routing,
    /// request binding) or an unhandled exception into Problem Details. It runs before the security middleware.
    /// </summary>
    /// <param name="app">The application builder.</param>
    internal static void UseApiProblems(this IApplicationBuilder app) =>
        app.Use(
            async (context, next) =>
            {
                if (!IsJsonApi(context.Request.Path))
                {
                    await next(context);
                    return;
                }
                var id = Correlate(context);
                try
                {
                    await next(context);
                }
                catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex) when (!context.Response.HasStarted)
                {
                    var status = ex is BadHttpRequestException bad ? bad.StatusCode : 500;
                    // A binding failure's message can quote the request, so only its type is logged.
                    if (status < 500)
                        Log.Warning(
                            "API request refused with {Status} ({Cause}), correlation {CorrelationId}.",
                            status,
                            ex.GetType().Name,
                            id
                        );
                    else
                        Log.Error(ex, "API request failed, correlation {CorrelationId}.", id);
                    context.Response.Clear();
                    context.Response.Headers[CorrelationHeader] = id;
                    context.Response.Headers.CacheControl = "no-store";
                    await WriteAsync(context, status);
                    return;
                }
                var response = context.Response;
                if (
                    !response.HasStarted
                    && response.StatusCode >= 400
                    && string.IsNullOrEmpty(response.ContentType)
                    && response.ContentLength is null or 0
                )
                    await WriteAsync(context, response.StatusCode);
            }
        );

    private static string Correlate(HttpContext context)
    {
        if (context.Items[CorrelationItem] is string known)
            return known;
        // Generated here, never taken from the caller. Audit rows and Gateway log lines carry the same value.
        var id = Guid.CreateVersion7().ToString("N");
        context.Items[CorrelationItem] = id;
        context.TraceIdentifier = id;
        context.Response.Headers[CorrelationHeader] = id;
        return id;
    }

    private static ProblemBody Body(int status, string detail, string? code)
    {
        code ??= ProblemCodes.For(status);
        var (slug, title) = ProblemCodes.All[code];
        return new(
            "urn:sailfold:problem:" + slug,
            title,
            status,
            detail,
            null,
            code,
            null,
            detail
        );
    }

    private static string DefaultDetail(int status) =>
        status switch
        {
            400 => "The request is malformed or has an invalid value. Check its fields and formats, then send it again. Updating the app may help.",
            401 => "This request needs a current sign-in. Sign in again and retry.",
            403 => "This account may not do that. Ask the household administrator to check its access, then sign in again.",
            404 => "There is nothing at this address that you can open. Refresh and choose a current item.",
            405 => "This address does not accept that method. Update the app, then try again.",
            413 => "The request is too large. Send less at once and retry.",
            415 => "The request's content type is not supported here. Update the app, then try again.",
            429 => "Too many requests arrived in a minute. Wait one minute and try again.",
            503 => "The Gateway is not ready. Wait a moment and try again; if it repeats, check the Gateway log.",
            < 500 => $"The request was refused with status {status}. Refresh and try again.",
            _ => "The Gateway failed while handling this request. Check whether the change was saved before retrying, and give the operator the correlation ID to find the cause in the Gateway log.",
        };

    private static Task WriteAsync(HttpContext context, ProblemBody body)
    {
        var id = Correlate(context);
        // A matched route's path has a known shape; an unmatched one is the caller's own text and is not repeated back.
        body = body with
        {
            Instance = context.GetEndpoint() is RouteEndpoint
                ? context.Request.PathBase.Add(context.Request.Path).ToUriComponent()
                : "urn:sailfold:request:" + id,
            CorrelationId = id,
        };
        context.Response.StatusCode = body.Status;
        if (HttpMethods.IsHead(context.Request.Method))
        {
            context.Response.ContentType = ContentType;
            return Task.CompletedTask;
        }
        return context.Response.WriteAsJsonAsync(
            body,
            Json,
            WantsPlainJson(context.Request) ? "application/json; charset=utf-8" : ContentType,
            context.RequestAborted
        );
    }

    /// <summary>
    /// True for a caller that accepts <c>application/json</c> and not the problem type. App builds released before Problem
    /// Details send exactly that and ignore a reply of any other type, so they get the same body as plain JSON.
    /// </summary>
    private static bool WantsPlainJson(HttpRequest request)
    {
        var accept = request.GetTypedHeaders().Accept;
        bool Names(string type) =>
            accept.Any(a => a.MediaType.Equals(type, StringComparison.OrdinalIgnoreCase));
        return Names("application/json") && !Names(ContentType);
    }

    /// <summary>A Problem Details reply; its occurrence and correlation identifier are filled in when it is written.</summary>
    private sealed class ProblemResult(ProblemBody body)
        : IResult,
            IStatusCodeHttpResult,
            IValueHttpResult
    {
        public int? StatusCode => body.Status;

        public object Value => body;

        public Task ExecuteAsync(HttpContext httpContext) => WriteAsync(httpContext, body);
    }
}
