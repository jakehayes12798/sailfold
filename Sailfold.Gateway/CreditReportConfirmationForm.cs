using System.Buffers;
using System.IO.Pipelines;
using System.Text;
using Sailfold.Lens.Finance.Services;
using Microsoft.Net.Http.Headers;

namespace Sailfold.Gateway;

/// <summary>Reads the edited fields posted by the credit-report review page.</summary>
internal static class CreditReportConfirmationForm
{
    private const string TokenField = "draftToken=";

    // The field name and a draft token of the greatest length accepted, with room to spare.
    private const int MaximumHeadLength = 256;

    /// <summary>Reads a credit-report confirmation form.</summary>
    /// <param name="request">The HTTP request posted by the review page.</param>
    /// <param name="admit">
    /// Called with the draft token, which the review page sends first, before the rest of the form is read; it throws to refuse
    /// the request. A form that does not begin with the token is checked with a null one.
    /// </param>
    /// <param name="cancellationToken">The token that cancels request processing.</param>
    /// <returns>The edited fields to confirm.</returns>
    /// <exception cref="CreditReportImportException">When the form has the wrong media type, is malformed, or exceeds the form limits.</exception>
    public static async Task<IFormCollection> ReadAsync(
        HttpRequest request,
        Action<string?> admit,
        CancellationToken cancellationToken
    )
    {
        if (
            !MediaTypeHeaderValue.TryParse(request.ContentType, out var mediaType)
            || !string.Equals(
                mediaType.MediaType.Value,
                "application/x-www-form-urlencoded",
                StringComparison.OrdinalIgnoreCase
            )
        )
            throw new CreditReportImportException(
                "The confirmation request must contain URL-encoded form fields. Return to the review page and confirm the report again."
            );

        admit(await PeekDraftTokenAsync(request.BodyReader, cancellationToken));
        try
        {
            return await request.ReadFormAsync(cancellationToken);
        }
        catch (InvalidDataException)
        {
            throw new CreditReportImportException(
                "The confirmation form is malformed, has too many fields, or contains a field that is too long. "
                    + "Return to the review page, shorten any edited text, and confirm again."
            );
        }
    }

    /// <summary>Looks at the first form field without consuming it, so the form can still be read whole.</summary>
    private static async Task<string?> PeekDraftTokenAsync(
        PipeReader reader,
        CancellationToken cancellationToken
    )
    {
        while (true)
        {
            var result = await reader.ReadAsync(cancellationToken);
            var buffer = result.Buffer;
            var head = buffer.Slice(0, Math.Min(buffer.Length, MaximumHeadLength));
            var end = head.PositionOf((byte)'&');
            if (end is null && !result.IsCompleted && buffer.Length < MaximumHeadLength)
            {
                reader.AdvanceTo(buffer.Start, buffer.End);
                continue;
            }
            var field = Encoding.ASCII.GetString(
                end is { } position ? head.Slice(0, position) : head
            );
            reader.AdvanceTo(buffer.Start);
            return field.StartsWith(TokenField, StringComparison.Ordinal)
                ? field[TokenField.Length..]
                : null;
        }
    }
}
