using System.Globalization;
using Sailfold.Lens.Finance.Services;
using Microsoft.AspNetCore.Mvc;

namespace Sailfold.Gateway;

/// <summary>
/// The credit report upload, review and confirm routes. Every step but the blank page needs the web session of the person who asked for
/// the link (<see cref="RequesterSession">RequesterSession</see>).
/// </summary>
internal static class CreditReportImportEndpoints
{
    /// <summary>The largest confirmation form, which carries the reviewed text of every page.</summary>
    private const int MaximumConfirmFormBytes = 16 * 1024 * 1024;

    /// <summary>Maps the <c>/finance/credit-report</c> routes.</summary>
    /// <param name="app">The web application.</param>
    internal static void MapCreditReportImport(this WebApplication app)
    {
        app.MapGet("/finance/credit-report/import", (HttpContext c) =>
            {
                c.Response.Headers.CacheControl = "no-store";
                c.Response.Headers["Referrer-Policy"] = "no-referrer";
                return Results.Content(
                    CreditReportImportPage.Upload((string)c.Items[WebHosting.CspNonceKey]!),
                    "text/html; charset=utf-8"
                );
            })
            .AllowAnonymous()
            .RequireRateLimiting(GatewayRateLimit.CreditReportImportLimit);
        app.MapPost("/finance/credit-report/recipient", async (HttpContext c, CreditReportImportFlow flow) =>
            {
                c.Response.Headers.CacheControl = "no-store";
                var state = c.Request.HasFormContentType
                    ? (await c.Request.ReadFormAsync(c.RequestAborted))["state"].FirstOrDefault()
                    : null;
                try
                {
                    var name = flow.Recipient(state, await RequesterSession.PersonAsync(c));
                    return Results.Json(new { message = RequesterSession.SavedTo(name) });
                }
                catch (CreditReportImportException exception)
                {
                    return Results.Json(
                        new { message = exception.Message },
                        statusCode: StatusCodes.Status400BadRequest
                    );
                }
            })
            .AllowAnonymous()
            .WithMetadata(new RequestSizeLimitAttribute(4 * 1024))
            .RequireRateLimiting(GatewayRateLimit.CreditReportImportLimit);
        var creditReportUploads = new CreditReportUploadSlots(2);
        app.MapPost("/finance/credit-report/preview", async (HttpContext c, CreditReportImportFlow flow) =>
            {
                c.Response.Headers.CacheControl = "no-store";
                c.Response.Headers["Referrer-Policy"] = "no-referrer";
                // Held from the first byte of the PDF until it has been parsed and cleared.
                IDisposable? slot = null;
                try
                {
                    var person = await RequesterSession.PersonAsync(c);
                    var (state, pdf) = await CreditReportUploadReader.ReadAsync(
                        c.Request,
                        token =>
                        {
                            flow.RequireActiveUploadLink(token, person);
                            slot = creditReportUploads.Enter();
                        },
                        c.RequestAborted
                    );
                    var preview = await flow.PreviewAsync(state, pdf, person);
                    return Results.Content(
                        CreditReportImportPage.Preview(preview),
                        "text/html; charset=utf-8"
                    );
                }
                catch (CreditReportImportException exception)
                {
                    return Results.Content(
                        CreditReportImportPage.Message("Report not imported", exception.Message),
                        "text/html; charset=utf-8",
                        statusCode: StatusCodes.Status400BadRequest
                    );
                }
                finally
                {
                    slot?.Dispose();
                }
            })
            .AllowAnonymous()
            .WithMetadata(
                new RequestSizeLimitAttribute(CreditReportImportFlow.MaximumPdfBytes + CreditReportUploadReader.MultipartOverheadLimit)
            )
            .RequireRateLimiting(GatewayRateLimit.CreditReportImportLimit);
        app.MapPost("/finance/credit-report/confirm", async (HttpContext c, CreditReportImportFlow flow) =>
            {
                c.Response.Headers.CacheControl = "no-store";
                c.Response.Headers["Referrer-Policy"] = "no-referrer";
                try
                {
                    var person = await RequesterSession.PersonAsync(c);
                    var form = await CreditReportConfirmationForm.ReadAsync(
                        c.Request,
                        token => flow.RequireActiveReviewDraft(token, person),
                        c.RequestAborted
                    );
                    if (!string.Equals(form["reviewed"].FirstOrDefault(), "true", StringComparison.Ordinal))
                        return Results.Content(
                            CreditReportImportPage.Message(
                                "Report not saved",
                                "Confirm that you reviewed the extracted text before saving."
                            ),
                            "text/html; charset=utf-8",
                            statusCode: StatusCodes.Status400BadRequest
                        );
                    if (
                        !DateOnly.TryParseExact(
                            form["reportDate"].FirstOrDefault(),
                            "yyyy-MM-dd",
                            CultureInfo.InvariantCulture,
                            DateTimeStyles.None,
                            out var reportDate
                        )
                    )
                        return Results.Content(
                            CreditReportImportPage.Message(
                                "Report not saved",
                                "Enter the report's as-of date in the date field, then try again."
                            ),
                            "text/html; charset=utf-8",
                            statusCode: StatusCodes.Status400BadRequest
                        );

                    if (
                        !int.TryParse(
                            form["pageCount"].FirstOrDefault(),
                            NumberStyles.None,
                            CultureInfo.InvariantCulture,
                            out var pageCount
                        ) || pageCount is < 1 or > CreditReportPdfParser.MaximumPages
                    )
                        throw new CreditReportImportException(
                            $"The review form must include between 1 and {CreditReportPdfParser.MaximumPages} report pages."
                        );
                    var pages = Enumerable
                        .Range(0, pageCount)
                        .Select(index => form[$"page_{index}"].FirstOrDefault() ?? "")
                        .ToArray();
                    var result = await flow.ConfirmAsync(
                        form["draftToken"].FirstOrDefault(),
                        form["bureau"].FirstOrDefault(),
                        reportDate,
                        pages,
                        person
                    );
                    var message = result.WasDuplicate
                        ? $"This report was already saved. No duplicate was created (report id: {result.ReportId})."
                        : $"The reviewed report was saved (report id: {result.ReportId}). The source PDF was not retained.";
                    return Results.Content(
                        CreditReportImportPage.Message("Report saved", message),
                        "text/html; charset=utf-8"
                    );
                }
                catch (CreditReportImportException exception)
                {
                    return Results.Content(
                        CreditReportImportPage.Message("Report not saved", exception.Message),
                        "text/html; charset=utf-8",
                        statusCode: StatusCodes.Status400BadRequest
                    );
                }
            })
            .AllowAnonymous()
            .WithMetadata(
                new RequestSizeLimitAttribute(MaximumConfirmFormBytes),
                new RequestFormLimitsAttribute
                {
                    ValueLengthLimit = CreditReportPdfParser.MaximumTextCharacters,
                    ValueCountLimit = CreditReportPdfParser.MaximumPages + 8,
                }
            )
            .RequireRateLimiting(GatewayRateLimit.CreditReportImportLimit);
    }
}
