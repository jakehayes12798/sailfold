using System.Text.Json.Nodes;
using Sailfold.Data;
using Sailfold.Lens.Health.Services;
using Sailfold.Lens.Wellness.Services;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using Scalar.AspNetCore;

namespace Sailfold.Gateway;

/// <summary>How a documented operation is signed in to.</summary>
internal enum ApiAuth
{
    /// <summary>No sign-in; the request itself carries whatever grants access.</summary>
    Anonymous,

    /// <summary>A phone app's bearer token.</summary>
    Phone,

    /// <summary>The web app's session cookie, with its CSRF header on changes.</summary>
    Web,

    /// <summary>Either of the two Sailfold apps.</summary>
    PhoneOrWeb,
}

/// <summary>What the OpenAPI document says about an operation beyond what its route and handler show.</summary>
/// <param name="Auth">The sign-in.</param>
/// <param name="Errors">The error statuses the operation itself answers with. Those every operation can give are added.</param>
/// <param name="RequestType">The body's contract, for a handler that reads the request itself.</param>
/// <param name="ContentType">That body's content type.</param>
/// <param name="FileField">The name of the file part of a multipart body; its <paramref name="RequestType"/> is the metadata part.</param>
/// <param name="ResponseContentType">The content type of a success that is a file, not JSON.</param>
internal sealed record ApiOperationDoc(
    ApiAuth Auth,
    int[] Errors,
    Type? RequestType = null,
    string ContentType = "application/json",
    string? FileField = null,
    string? ResponseContentType = null
);

/// <summary>
/// The OpenAPI document of the Gateway's JSON API, generated from endpoint metadata, and its interactive page
/// (docs/standards/http-api-guidelines.md). Only the paths <see cref="ApiProblem.IsJsonApi">IsJsonApi</see> accepts are in it.
/// </summary>
internal static class ApiDocs
{
    /// <summary>The document's name; its address is <c>/openapi/v1.json</c>.</summary>
    internal const string DocumentName = "v1";

    /// <summary>The setting that turns the document and its page on or off.</summary>
    internal const string EnabledKey = "Gateway:ApiDocs:Enabled";

    // What a request is refused without, by body type. The records list every member as required, or mark one nullable
    // that the validator insists on, so each list follows the validator instead.
    private static readonly Dictionary<Type, string[]> RequestRequired = new()
    {
        [typeof(HealthConnectBatch)] = ["sourceSystem", "collectorVersion", "batchId", "items"],
        [typeof(HealthConnectItem)] = ["kind", "sourceKey", "dataOrigin", "start", "end"],
        [typeof(HealthConnectQuantity)] = ["value", "unit"],
        [typeof(HealthConnectActivity)] = ["system", "code"],
        [typeof(UsageBatch)] = ["sourceSystem", "collectorVersion", "deviceId", "usageAccess", "collectedAt", "timeZone", "days"],
        [typeof(LocationReport)] = ["revision", "mode", "state", "observedAt"],
        [typeof(UsageDayUpload)] = ["date", "start", "end", "complete", "totalSeconds", "apps"],
        [typeof(AppUsageUpload)] = ["package", "seconds"],
        [typeof(AttachmentEndpoint.AttachmentMetadata)] = ["kind", "recordId"],
        [typeof(MobileRecordingEndpoint.RecordingMetadata)] = [],
        [typeof(WebPushSubscription)] = ["endpoint", "keys", "enable"],
        [typeof(WebPushKeys)] = ["p256dh", "auth"],
        [typeof(WebPushRemoval)] = ["endpoint"],
    };

    private const string BearerScheme = "phoneBearer";
    private const string CookieScheme = "webSession";
    private const string CsrfScheme = "webCsrf";

    /// <summary>Describes a JSON endpoint. Every one needs this; CI refuses the document otherwise.</summary>
    /// <param name="endpoint">The endpoint.</param>
    /// <param name="operationId">The stable operation identifier.</param>
    /// <param name="tag">The group it is listed under.</param>
    /// <param name="summary">One line.</param>
    /// <param name="description">What it does, and what a repeated call does.</param>
    /// <param name="doc">Sign-in, errors and body.</param>
    /// <returns>The same builder.</returns>
    internal static RouteHandlerBuilder Documented(
        this RouteHandlerBuilder endpoint,
        string operationId,
        string tag,
        string summary,
        string description,
        ApiOperationDoc doc
    )
    {
        endpoint.WithTags(tag).WithSummary(summary).WithDescription(description).WithMetadata(doc);
        // A route is mapped twice (ApiRoutes.MapApi). The older address keeps its identifier, so it stays unchanged.
        endpoint.Add(builder =>
        {
            var id = IsVersioned(((RouteEndpointBuilder)builder).RoutePattern.RawText!) ? operationId + "V1" : operationId;
            builder.Metadata.Add(new EndpointNameMetadata(id));
            builder.Metadata.Add(new RouteNameMetadata(id));
        });
        return endpoint;
    }

    private static bool IsVersioned(string route) =>
        ("/" + route.TrimStart('/')).StartsWith(ApiRoutes.Prefix + "/", StringComparison.Ordinal);

    /// <summary>Registers the document generator.</summary>
    /// <param name="services">The service collection.</param>
    internal static void AddApiDocs(this IServiceCollection services) =>
        services.AddOpenApi(
            DocumentName,
            options =>
            {
                options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_1;
                options.ShouldInclude = description => ApiProblem.IsJsonApi("/" + description.RelativePath);
                options.AddDocumentTransformer(DescribeDocument);
                options.AddOperationTransformer(DescribeOperationAsync);
                // Request binding also reads numbers from strings; the contract promises and asks for numbers.
                options.AddSchemaTransformer(
                    (schema, context, _) =>
                    {
                        if (RequestRequired.TryGetValue(context.JsonTypeInfo.Type, out var required))
                        {
                            schema.Required = new HashSet<string>(required);
                            foreach (var name in required)
                                if (schema.Properties?[name] is OpenApiSchema { Type: { } allowed } property)
                                    property.Type = allowed & ~JsonSchemaType.Null;
                        }
                        if (schema.Type is { } type && type.HasFlag(JsonSchemaType.String)
                            && (type & (JsonSchemaType.Integer | JsonSchemaType.Number)) != 0)
                        {
                            schema.Type = type & ~JsonSchemaType.String;
                            schema.Pattern = null;
                        }
                        return Task.CompletedTask;
                    }
                );
            }
        );

    /// <summary>
    /// Whether the document and its page are served: <see cref="EnabledKey">EnabledKey</see> when set, otherwise only in
    /// Development, so an installed Gateway does not expose them.
    /// </summary>
    /// <param name="configuration">The Gateway configuration.</param>
    /// <param name="environment">The host environment.</param>
    /// <returns>Whether to map them.</returns>
    /// <exception cref="InvalidOperationException">The setting is neither true nor false.</exception>
    internal static bool Enabled(IConfiguration configuration, IHostEnvironment environment)
    {
        var value = configuration[EnabledKey];
        if (string.IsNullOrWhiteSpace(value))
            return environment.IsDevelopment();
        return bool.TryParse(value, out var enabled)
            ? enabled
            : throw new InvalidOperationException(
                $"{EnabledKey} is '{value}'. Set it to true or false, or remove it to serve the API documentation only in Development."
            );
    }

    /// <summary>Maps <c>/openapi/v1.json</c> and the Scalar page at <c>/scalar</c> when they are enabled.</summary>
    /// <param name="app">The web application.</param>
    internal static void MapApiDocs(this WebApplication app)
    {
        if (!Enabled(app.Configuration, app.Environment))
            return;
        app.MapOpenApi().AllowAnonymous();
        app.MapScalarApiReference(
                "/scalar",
                (options, http) =>
                {
                    options
                        .WithTitle("Sailfold Gateway API")
                        .AddDocument(DocumentName)
                        // The page's scripts must carry this request's Content-Security-Policy nonce.
                        .WithNonce((string)http.Items[WebHosting.CspNonceKey]!)
                        // Nothing is fetched from or sent to another host.
                        .DisableDefaultFonts()
                        .DisableTelemetry()
                        .DisableAgent()
                        .DisableMcp();
                }
            )
            .AllowAnonymous();
    }

    private static Task DescribeDocument(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken ct
    )
    {
        // Nothing that depends on the build or the address, so the same source always gives the same document.
        document.Info = new OpenApiInfo
        {
            Title = "Sailfold Gateway API",
            Version = DocumentName,
            Description =
                "The JSON endpoints the Sailfold web and mobile apps use. Errors are RFC 9457 Problem Details; branch on `code`.",
        };
        document.Servers = [];
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes = new Dictionary<string, IOpenApiSecurityScheme>
        {
            [BearerScheme] = new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                Description = "A Sailfold phone app's access token from the household's identity provider.",
            },
            [CookieScheme] = new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.ApiKey,
                In = ParameterLocation.Cookie,
                Name = WebSignIn.CookieName,
                Description = "The web app's session cookie, set by signing in at /web/signin.",
            },
            [CsrfScheme] = new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.ApiKey,
                In = ParameterLocation.Header,
                Name = WebSignIn.CsrfHeader,
                Description = "The csrfToken of /api/v1/web/session, required with the session cookie on anything but a read.",
            },
        };
        return Task.CompletedTask;
    }

    private static async Task DescribeOperationAsync(
        OpenApiOperation operation,
        OpenApiOperationTransformerContext context,
        CancellationToken ct
    )
    {
        if (context.Description.ActionDescriptor.EndpointMetadata.OfType<ApiOperationDoc>().LastOrDefault() is not { } doc)
            return;
        var document = context.Document!;
        var reads = HttpMethods.IsGet(context.Description.HttpMethod!);

        operation.Security = [];
        // Not marked deprecated: the breaking-change check lets a deprecated path be removed, and these must not be yet.
        if (!IsVersioned(context.Description.RelativePath!))
            operation.Description +=
                $" This older address is kept for installed app builds; use the one under {ApiRoutes.Prefix}.";
        OpenApiSecurityRequirement Requirement(params string[] schemes) =>
            schemes.Aggregate(
                new OpenApiSecurityRequirement(),
                (requirement, scheme) =>
                {
                    requirement[new OpenApiSecuritySchemeReference(scheme, document)] = [];
                    return requirement;
                }
            );
        if (doc.Auth is ApiAuth.Phone or ApiAuth.PhoneOrWeb)
            operation.Security.Add(Requirement(BearerScheme));
        if (doc.Auth is ApiAuth.Web or ApiAuth.PhoneOrWeb)
            operation.Security.Add(reads ? Requirement(CookieScheme) : Requirement(CookieScheme, CsrfScheme));

        async Task<IOpenApiSchema> Schema(Type type)
        {
            var schema = await context.GetOrCreateSchemaAsync(type, cancellationToken: ct);
            var name = type.Name;
            document.AddComponent(name, schema);
            return new OpenApiSchemaReference(name, document);
        }

        if (doc.FileField is { } field)
        {
            var form = new OpenApiSchema
            {
                Type = JsonSchemaType.Object,
                Properties = new Dictionary<string, IOpenApiSchema>
                {
                    [field] = new OpenApiSchema
                    {
                        Type = JsonSchemaType.String,
                        Format = "binary",
                        Description = "The file, with its name.",
                    },
                },
                Required = new HashSet<string> { field },
            };
            if (doc.RequestType is { } metadata)
            {
                form.Properties["metadata"] = await Schema(metadata);
                if (RequestRequired.TryGetValue(metadata, out var members) && members.Length > 0)
                    form.Required.Add("metadata");
            }
            operation.RequestBody = Body("multipart/form-data", form, "One file and its details.");
        }
        else if (doc.RequestType is { } request)
            operation.RequestBody = Body(doc.ContentType, await Schema(request), "The request.");

        operation.Responses ??= [];
        if (doc.ResponseContentType is { } file)
            operation.Responses["200"] = new OpenApiResponse
            {
                Description = "The file. A Range request gets 206 with that part.",
                Content = new Dictionary<string, IOpenApiMediaType>
                {
                    [file] = new OpenApiMediaType { Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "binary" } },
                },
            };
        foreach (var (code, response) in operation.Responses.ToList())
            if (code.StartsWith('2') && response is OpenApiResponse success)
                success.Description = success.Description is { Length: > 0 } and not "OK" and not "No Content"
                    ? success.Description
                    : code == "204" ? "Done; there is no body." : "Succeeded.";

        var problem = await Schema(typeof(ProblemBody));
        int[] shared = doc.Auth == ApiAuth.Anonymous ? [429, 500] : [401, 403, 429, 500];
        foreach (var status in shared.Concat(doc.Errors).Distinct().Order())
        {
            var (_, title) = ProblemCodes.All[ProblemCodes.For(status)];
            operation.Responses[status.ToString(System.Globalization.CultureInfo.InvariantCulture)] = new OpenApiResponse
            {
                Description = title + ".",
                Content = new Dictionary<string, IOpenApiMediaType>
                {
                    [ApiProblem.ContentType] = new OpenApiMediaType { Schema = problem },
                },
            };
        }

        foreach (var parameter in operation.Parameters ?? [])
            if (parameter is OpenApiParameter { Description: null or "" } open)
                open.Description = $"The {open.Name}.";
        if (operation.RequestBody is OpenApiRequestBody { Description: null or "" } body)
            body.Description = "The request.";
    }

    private static OpenApiRequestBody Body(string contentType, IOpenApiSchema schema, string description) =>
        new()
        {
            Description = description,
            Required = true,
            Content = new Dictionary<string, IOpenApiMediaType> { [contentType] = new OpenApiMediaType { Schema = schema } },
        };
}
