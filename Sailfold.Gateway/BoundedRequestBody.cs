using System.Text;
using Sailfold.Core.Import;

namespace Sailfold.Gateway;

/// <summary>Reads the body of a request that arrives without a sign-in, up to a limit.</summary>
internal static class BoundedRequestBody
{
    /// <summary>The largest Plaid webhook accepted; Plaid's are a few kilobytes.</summary>
    public const int PlaidWebhookBytes = 64 * 1024;

    /// <summary>The largest post accepted from the Plaid Link page; it allows several hundred account names.</summary>
    public const int PlaidCallbackBytes = 256 * 1024;

    /// <summary>Reads the body, or nothing when it is larger than <paramref name="maximumBytes"/>.</summary>
    /// <param name="request">The request.</param>
    /// <param name="maximumBytes">The most bytes accepted.</param>
    /// <param name="cancellationToken">The token that cancels request processing.</param>
    /// <returns>The body as UTF-8 text; null when it is too large.</returns>
    public static async Task<string?> ReadAsync(
        HttpRequest request,
        int maximumBytes,
        CancellationToken cancellationToken
    ) =>
        await ReadBytesAsync(request, maximumBytes, cancellationToken) is { } bytes
            ? Encoding.UTF8.GetString(bytes)
            : null;

    /// <summary>Reads the body's exact bytes, which a signature covers, or nothing when it is larger than <paramref name="maximumBytes"/>.</summary>
    /// <param name="request">The request.</param>
    /// <param name="maximumBytes">The most bytes accepted.</param>
    /// <param name="cancellationToken">The token that cancels request processing.</param>
    /// <returns>The body; null when it is too large.</returns>
    public static async Task<byte[]?> ReadBytesAsync(
        HttpRequest request,
        int maximumBytes,
        CancellationToken cancellationToken
    )
    {
        if (request.ContentLength > maximumBytes)
            return Refuse(request, maximumBytes);
        try
        {
            return await BoundedUpload.ReadAsync(
                request.Body,
                maximumBytes,
                () => new InvalidDataException(),
                cancellationToken
            );
        }
        catch (InvalidDataException)
        {
            return Refuse(request, maximumBytes);
        }
        // A body sent without a length is stopped by the server's own limit first.
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return Refuse(request, maximumBytes);
        }
    }

    private static byte[]? Refuse(HttpRequest request, int maximumBytes)
    {
        Serilog.Log.Warning(
            "A request to {Path} was refused because its body is larger than {MaximumBytes} bytes. If it was a real one, raise the limit in BoundedRequestBody.",
            request.Path.Value,
            maximumBytes
        );
        return null;
    }
}
