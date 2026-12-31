using Sailfold.Core.Auditing;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Microsoft.AspNetCore.Mvc;

namespace Sailfold.Gateway;

/// <summary>Asks for a new webhook address and secrets.</summary>
/// <param name="Replace">True to replace the existing ones, which stops them at once.</param>
internal sealed record WebhookIssueRequest(bool Replace);

/// <summary>A newly issued address and secrets, shown once.</summary>
/// <param name="Address">The full address senders post to.</param>
/// <param name="SecretHeaderName">The header for apps that cannot sign.</param>
/// <param name="SecretHeader">That header's value.</param>
/// <param name="SigningSecret">The HMAC key, or null when the host has no document key.</param>
internal sealed record WebhookIssued(string Address, string SecretHeaderName, string SecretHeader, string? SigningSecret);

/// <summary>A delivery's outcome.</summary>
/// <param name="Status"><c>accepted</c> or <c>duplicate</c>.</param>
internal sealed record WebhookReceipt(string Status);

/// <summary>
/// The inbound webhook other apps post to, and the signed-in setup routes of the web and phone apps. Issuing secrets is a
/// route of the apps only, not an MCP tool, so no assistant ever holds them (docs/mcp-tools.md).
/// </summary>
internal static class InboundWebhookEndpoints
{
    /// <summary>The rate limit of deliveries.</summary>
    internal const string DeliveryLimit = "webhook-delivery";

    /// <summary>The rate limit of the setup routes.</summary>
    internal const string SetupLimit = "webhook-setup";

    private const string SetupRoute = ApiRoutes.Prefix + "/webhooks/inbound";

    /// <summary>Maps the delivery route and the setup routes.</summary>
    /// <param name="app">The web application.</param>
    /// <param name="options">The bound Gateway options.</param>
    internal static void MapInboundWebhooks(this WebApplication app, GatewayOptions options)
    {
        app.MapPost(InboundWebhookStore.Path + "{token}", ReceiveAsync)
            .AllowAnonymous()
            // Above the delivery limit, so an over-size body sent without a length is still read far enough to answer with the cause.
            .WithMetadata(new RequestSizeLimitAttribute(4 * InboundWebhookStore.MaxBody))
            .RequireRateLimiting(DeliveryLimit);

        app.MapGet(SetupRoute, (HttpContext context, InboundWebhookStore store) =>
                SignedInAsync(context, false, async () =>
                    Results.Json(InboundEventTools.Setup(options.PublicUrl, await store.StatusAsync(context.RequestAborted)))))
            .RequireAuthorization(GatewayPolicy.KnownUser)
            .RequireRateLimiting(SetupLimit)
            .Produces<WebhookSetup>()
            .Documented(
                "getInboundWebhook",
                "Events from other apps",
                "How to send events to this household",
                "Says whether an address has been issued, with sample payloads. It returns no secret.",
                new(ApiAuth.PhoneOrWeb, [403])
            );

        app.MapPost(SetupRoute, (WebhookIssueRequest request, HttpContext context, InboundWebhookStore store) =>
                SignedInAsync(context, true, async () =>
                    await store.IssueAsync(request.Replace, context.RequestAborted) is { } issued
                        ? Results.Json(new WebhookIssued(
                            options.PublicUrl.TrimEnd('/') + InboundWebhookStore.Path + issued.Token,
                            InboundWebhookStore.SecretHeader,
                            issued.SecretHeader,
                            issued.SigningSecret))
                        : ApiProblem.Result(
                            409,
                            "This household already has a webhook address. Send replace=true to issue new values; the old address and secrets then stop working.")))
            .RequireAuthorization(GatewayPolicy.KnownUser)
            .RequireRateLimiting(SetupLimit)
            .Produces<WebhookIssued>()
            .Documented(
                "issueInboundWebhook",
                "Events from other apps",
                "Issue the webhook address and secrets",
                "Returns them once. Replacing needs replace=true and stops the old values at once.",
                new(ApiAuth.PhoneOrWeb, [400, 403, 409, 415], typeof(WebhookIssueRequest))
            );
    }

    private static async Task<IResult> ReceiveAsync(
        string token,
        HttpContext context,
        InboundWebhookStore store,
        ILoggerFactory logs
    )
    {
        context.Response.Headers.CacheControl = "no-store";
        var request = context.Request;
        if (
            await BoundedRequestBody.ReadBytesAsync(request, InboundWebhookStore.MaxBody, context.RequestAborted)
            is not { } body
        )
            return Answer(
                StatusCodes.Status413PayloadTooLarge,
                $"The delivery is larger than {InboundWebhookStore.MaxBody} bytes. Send one event with a shorter title and detail.");
        var result = await store.DeliverAsync(
            token,
            new(
                request.Headers[InboundWebhookStore.SecretHeader].FirstOrDefault(),
                request.Headers[InboundWebhookStore.TimestampHeader].FirstOrDefault(),
                request.Headers[InboundWebhookStore.SignatureHeader].FirstOrDefault()
            ),
            body,
            context.RequestAborted
        );
        var status = result.Status switch
        {
            DeliveryStatus.Accepted or DeliveryStatus.Duplicate => StatusCodes.Status200OK,
            DeliveryStatus.UnknownAddress => StatusCodes.Status404NotFound,
            DeliveryStatus.Unauthorized => StatusCodes.Status401Unauthorized,
            _ => StatusCodes.Status400BadRequest,
        };
        if (status == StatusCodes.Status200OK)
            return Results.Json(new WebhookReceipt(result.Status == DeliveryStatus.Accepted ? "accepted" : "duplicate"));
        // Only the fixed category: the message can quote what the sender put in the body, which may be personal.
        logs.CreateLogger(typeof(InboundWebhookEndpoints)).LogWarning(
            "Webhook delivery refused with {Status} ({Category}). The sender received the cause and next step in the response.",
            status,
            result.Status);
        return Answer(status, result.Message);
    }

    private static IResult Answer(int status, string cause) => Results.Json(new { error = cause }, statusCode: status);

    // The session features are set by the Gateway's session checks for this route's rate limit name.
    internal static async Task<IResult> SignedInAsync(HttpContext context, bool write, Func<Task<IResult>> handle)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (MemberSession.From(context) is null)
            return ApiProblem.Result(403, "Webhook setup needs a member signed in to the phone or web app. Sign in there and retry.");
        if (write && GatewayPolicy.AccessOf(context.User) != "write")
            return ApiProblem.Result(403, "This account can only read. Ask the household administrator for write access, then sign in again.");
        using var audit = AuditContext.Begin(GatewayToolFilters.Caller(context), "remote", context.TraceIdentifier);
        try
        {
            return await handle();
        }
        catch (UnauthorizedAccessException ex) when (ToolErrors.IsCallerFacing(ex))
        {
            return ApiProblem.Result(403, ex.Message);
        }
        catch (ToolException ex)
        {
            return ApiProblem.Result(409, ex.Message);
        }
    }
}
