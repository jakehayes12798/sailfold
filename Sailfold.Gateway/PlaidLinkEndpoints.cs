using System.Net;
using System.Text.Json;
using Sailfold.Lens.Finance.Services;
using Microsoft.AspNetCore.Mvc;

namespace Sailfold.Gateway;

/// <summary>
/// The page a link from <c>start_plaid_link</c> opens. It names whose records the bank is saved to, and opens Plaid only for a browser
/// signed in to the web app as the person who asked (<see cref="RequesterSession">RequesterSession</see>).
/// </summary>
internal static class PlaidLinkEndpoints
{
    /// <summary>The route.</summary>
    internal const string Route = "/plaid/link";

    private const string Gone =
        "<p>This link has expired or was already used. Ask your assistant for a new one.</p>";

    /// <summary>Maps the page, its button, its callback and Plaid's webhook.</summary>
    /// <param name="app">The web application.</param>
    internal static void MapPlaidLinkPage(this WebApplication app)
    {
        app.MapGet("/plaid/link", (HttpContext c, PlaidWebLink plaid) =>
            {
                c.Response.Headers.CacheControl = "no-store";
                c.Response.Headers["Referrer-Policy"] = "no-referrer";
                var state = c.Request.Query["state"].FirstOrDefault();
                return plaid.Find(state) is { } pending
                    ? RequesterSession.Page(
                        $"<h1>Link an account</h1><p>{WebUtility.HtmlEncode(RequesterSession.SavedTo(pending.PersonName))}</p><p>Continue only if you asked for this link.</p>{RequesterSession.ContinueForm(Route, state!)}",
                        200
                    )
                    : RequesterSession.Page(Gone, 400);
            })
            .AllowAnonymous()
            .RequireRateLimiting(GatewayRateLimit.PlaidLinkLimit);
        app.MapPost("/plaid/link", async (HttpContext c, PlaidWebLink plaid) =>
            {
                c.Response.Headers.CacheControl = "no-store";
                c.Response.Headers["Referrer-Policy"] = "no-referrer";
                var state = c.Request.HasFormContentType
                    ? (await c.Request.ReadFormAsync(c.RequestAborted))["state"].FirstOrDefault()
                    : null;
                if (plaid.Find(state) is not { } pending)
                    return RequesterSession.Page(Gone, 400);
                if (await RequesterSession.PersonAsync(c) != pending.CallerPersonId)
                    return RequesterSession.Refused(Route, state!);
                return plaid.LinkTokenFor(state) is { } token
                    ? Results.Content(
                        PlaidLinkPage.Render(
                            state!,
                            token,
                            (string)c.Items[WebHosting.CspNonceKey]!,
                            RequesterSession.SavedTo(pending.PersonName)
                        ),
                        "text/html; charset=utf-8"
                    )
                    : RequesterSession.Page(Gone, 400);
            })
            .AllowAnonymous()
            .WithMetadata(new RequestSizeLimitAttribute(4 * 1024))
            .RequireRateLimiting(GatewayRateLimit.PlaidLinkLimit);
        app.MapPost("/plaid/callback", async (HttpContext c, PlaidWebLink plaid) =>
            {
                c.Response.Headers.CacheControl = "no-store";
                PlaidCallbackBody? body = null;
                if (c.Request.HasJsonContentType())
                {
                    if (
                        await BoundedRequestBody.ReadAsync(
                            c.Request,
                            BoundedRequestBody.PlaidCallbackBytes,
                            c.RequestAborted
                        )
                        is not { } json
                    )
                        return Results.Json(
                            new
                            {
                                message = "Linking did not finish because the sign-in page sent too much data. Ask your assistant for a new link and select fewer accounts.",
                            },
                            statusCode: StatusCodes.Status413PayloadTooLarge
                        );
                    try
                    {
                        body = JsonSerializer.Deserialize<PlaidCallbackBody>(
                            json,
                            JsonSerializerOptions.Web
                        );
                    }
                    catch (JsonException)
                    {
                        body = null;
                    }
                }
                var result = await plaid.CompleteAsync(
                    body?.State,
                    body?.PublicToken,
                    body?.InstitutionName,
                    body?.Accounts,
                    await RequesterSession.PersonAsync(c)
                );
                return Results.Json(
                    new { message = result.Message },
                    statusCode: result.Kind == PlaidCallbackKind.Connected ? 200 : 400
                );
            })
            .AllowAnonymous()
            .WithMetadata(new RequestSizeLimitAttribute(BoundedRequestBody.PlaidCallbackBytes))
            .RequireRateLimiting(GatewayRateLimit.PlaidCallbackLimit);
        app.MapPost("/plaid/webhook", async (HttpContext c, PlaidWebLink plaid) =>
            {
                // An unsigned request is refused before its body is read.
                var signature = c.Request.Headers["Plaid-Verification"].FirstOrDefault();
                if (string.IsNullOrEmpty(signature))
                    return Results.Unauthorized();
                if (
                    await BoundedRequestBody.ReadAsync(
                        c.Request,
                        BoundedRequestBody.PlaidWebhookBytes,
                        c.RequestAborted
                    )
                    is not { } body
                )
                    return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
                return await plaid.HandleWebhookAsync(body, signature)
                    ? Results.Ok()
                    : Results.Unauthorized();
            })
            .AllowAnonymous()
            .WithMetadata(new RequestSizeLimitAttribute(BoundedRequestBody.PlaidWebhookBytes))
            .RequireRateLimiting(GatewayRateLimit.PlaidWebhookLimit);
    }
}

/// <summary>The JSON the hosted Plaid Link page posts to /plaid/callback.</summary>
public sealed record PlaidCallbackBody(
    string? State,
    string? PublicToken,
    string? InstitutionName,
    List<LinkedAccountInfo?>? Accounts
);
