using System.Security.Cryptography;
using Sailfold.Core.Import;
using Sailfold.Core.Tools;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;

namespace Sailfold.Gateway;

/// <summary>The messages of one kind of upload, each saying what failed and what to do next.</summary>
/// <param name="NotMultipart">The request is not multipart form data.</param>
/// <param name="BadBoundary">The form boundary is missing or invalid.</param>
/// <param name="BadFileName">The file has no usable name.</param>
/// <param name="ExtraPart">The form has more than one file or metadata field, or another field.</param>
/// <param name="NoFile">The form has no file.</param>
internal sealed record UploadMessages(
    string NotMultipart,
    string BadBoundary,
    string BadFileName,
    string ExtraPart,
    string NoFile
);

/// <summary>
/// Reads a form holding one <c>file</c> and at most one <c>metadata</c> field into memory, within set sizes. Nothing is written
/// to disk, so an upload is never left unencrypted in a temporary file.
/// </summary>
internal static class MultipartUpload
{
    /// <summary>Reads the form. The caller clears the returned buffers.</summary>
    /// <param name="request">The request.</param>
    /// <param name="maxFileBytes">The largest file.</param>
    /// <param name="maxMetadataBytes">The largest metadata field.</param>
    /// <param name="maxRequestBytes">The largest request.</param>
    /// <param name="messages">What to say when the form is refused.</param>
    /// <param name="token">Cancels the read.</param>
    /// <returns>The file name, the file and the metadata bytes, if sent.</returns>
    /// <exception cref="ToolException">The form is not one file with at most one metadata field.</exception>
    /// <exception cref="BadHttpRequestException">A part is too large (status 413).</exception>
    /// <exception cref="InvalidDataException">The form is malformed.</exception>
    internal static Task<(string FileName, byte[] File, byte[]? Metadata)> ReadAsync(
        HttpRequest request,
        long maxFileBytes,
        int maxMetadataBytes,
        long maxRequestBytes,
        UploadMessages messages,
        CancellationToken token
    ) =>
        ReadAsync(
            request,
            (_, body) => ReadPartAsync(body, maxFileBytes, token),
            bytes => CryptographicOperations.ZeroMemory(bytes),
            maxMetadataBytes,
            maxRequestBytes,
            messages,
            token
        );

    /// <summary>Reads the same form, handing the file part to the caller as a stream so it need not be held in memory.</summary>
    /// <typeparam name="TFile">What the caller makes of the file.</typeparam>
    /// <param name="request">The request.</param>
    /// <param name="readFile">Consumes the file, given its name.</param>
    /// <param name="discard">Releases the result when the rest of the form is refused.</param>
    /// <param name="maxMetadataBytes">The largest metadata field.</param>
    /// <param name="maxRequestBytes">The largest request.</param>
    /// <param name="messages">What to say when the form is refused.</param>
    /// <param name="token">Cancels the read.</param>
    /// <returns>The file name, the caller's result and the metadata bytes, if sent.</returns>
    /// <exception cref="ToolException">The form is not one file with at most one metadata field.</exception>
    /// <exception cref="BadHttpRequestException">The metadata is too large (status 413).</exception>
    /// <exception cref="InvalidDataException">The form is malformed.</exception>
    internal static async Task<(string FileName, TFile File, byte[]? Metadata)> ReadAsync<TFile>(
        HttpRequest request,
        Func<string, Stream, Task<TFile>> readFile,
        Action<TFile> discard,
        int maxMetadataBytes,
        long maxRequestBytes,
        UploadMessages messages,
        CancellationToken token
    )
        where TFile : class
    {
        if (
            !MediaTypeHeaderValue.TryParse(request.ContentType, out var media)
            || !string.Equals(
                media.MediaType.Value,
                "multipart/form-data",
                StringComparison.OrdinalIgnoreCase
            )
        )
            throw new ToolException(messages.NotMultipart);
        var boundary = HeaderUtilities.RemoveQuotes(media.Boundary).Value;
        if (string.IsNullOrWhiteSpace(boundary) || boundary.Length > 128)
            throw new ToolException(messages.BadBoundary);
        var reader = new MultipartReader(boundary, request.Body)
        {
            BodyLengthLimit = maxRequestBytes,
            HeadersLengthLimit = 8192,
            HeadersCountLimit = 8,
        };
        string? fileName = null;
        TFile? content = null;
        byte[]? metadata = null;
        try
        {
            while (await reader.ReadNextSectionAsync(token) is { } part)
            {
                if (
                    !ContentDispositionHeaderValue.TryParse(
                        part.ContentDisposition,
                        out var disposition
                    )
                )
                    throw new InvalidDataException();
                var field = HeaderUtilities.RemoveQuotes(disposition.Name).Value;
                if (field == "file" && content is null)
                {
                    // filename* arrives decoded. The Android app's expo/fetch percent-encodes
                    // plain filename, so decode it before it is checked.
                    var encoded = HeaderUtilities.RemoveQuotes(disposition.FileName).Value;
                    fileName = HeaderUtilities.RemoveQuotes(disposition.FileNameStar).Value
                        ?? (encoded is null ? null : Uri.UnescapeDataString(encoded));
                    if (
                        string.IsNullOrWhiteSpace(fileName)
                        || !PendingFolder.IsFileName(fileName)
                        || fileName.Length > 255
                    )
                        throw new ToolException(messages.BadFileName);
                    content = await readFile(fileName, part.Body);
                }
                else if (field == "metadata" && metadata is null)
                    metadata = await ReadPartAsync(part.Body, maxMetadataBytes, token);
                else
                    throw new ToolException(messages.ExtraPart);
            }
            if (fileName is null || content is null)
                throw new ToolException(messages.NoFile);
            var result = (fileName, content, metadata);
            content = null;
            metadata = null;
            return result;
        }
        finally
        {
            if (content is not null)
                discard(content);
            if (metadata is not null)
                CryptographicOperations.ZeroMemory(metadata);
        }
    }

    private static Task<byte[]> ReadPartAsync(Stream input, long maximum, CancellationToken token) =>
        BoundedUpload.ReadAsync(
            input,
            maximum,
            () =>
                new BadHttpRequestException(
                    "Upload section too large.",
                    StatusCodes.Status413PayloadTooLarge
                ),
            token
        );
}
