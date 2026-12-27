using SkiaSharp;

namespace Sailfold.Gateway;

/// <summary>
/// Makes the copy of a photo an assistant receives: always re-encoded and upright, whatever its size, so the location and other
/// details embedded in the file are never sent to the AI service. AI clients also limit how large a tool result may be, so a large
/// photo is scaled down. The stored original is never changed.
/// </summary>
internal static class AttachmentPreview
{
    private const int MaxSide = 1568;
    private const int MaxPixels = 100_000_000;

    /// <summary>The image to send, or why none is sent.</summary>
    /// <param name="bytes">The stored photo.</param>
    /// <param name="contentType">Its media type.</param>
    /// <returns>The bytes and media type, or nulls, and a note saying which.</returns>
    internal static (byte[]? Bytes, string? ContentType, string Note) For(
        byte[] bytes,
        string contentType
    )
    {
        if (contentType == "image/heic")
            return (
                null,
                null,
                "Not sent: assistants cannot display HEIC photos. Open the link to view it."
            );
        return Reencode(bytes) is { } copy
            ? (
                copy,
                "image/jpeg",
                "A copy without the embedded location follows; open the link for the original."
            )
            : (
                null,
                null,
                "Not sent: a copy without its embedded details could not be made from this file. Open the link to view it."
            );
    }

    private static byte[]? Reencode(byte[] bytes)
    {
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        if (codec is null || (long)codec.Info.Width * codec.Info.Height > MaxPixels)
            return null;
        using var original = SKBitmap.Decode(codec);
        if (original is null)
            return null;
        var factor = Math.Min(1f, (float)MaxSide / Math.Max(original.Width, original.Height));
        var width = Math.Max(1, (int)Math.Round(original.Width * factor));
        var height = Math.Max(1, (int)Math.Round(original.Height * factor));
        // A phone records how it was held instead of turning the pixels, so turn them here.
        var origin = codec.EncodedOrigin;
        var sideways = origin >= SKEncodedOrigin.LeftTop;
        using var surface = SKSurface.Create(
            new SKImageInfo(sideways ? height : width, sideways ? width : height)
        );
        if (surface is null)
            return null;
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White);
        canvas.SetMatrix(Orientation(origin, width, height));
        using var image = SKImage.FromBitmap(original);
        canvas.DrawImage(
            image,
            new SKRect(0, 0, width, height),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear)
        );
        using var snapshot = surface.Snapshot();
        using var encoded = snapshot.Encode(SKEncodedImageFormat.Jpeg, 80);
        return encoded?.ToArray();
    }

    // The EXIF orientations, as the matrix that puts a width-by-height picture upright.
    private static SKMatrix Orientation(SKEncodedOrigin origin, int width, int height) =>
        origin switch
        {
            SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, width, 0, 1, 0, 0, 0, 1),
            SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, width, 0, -1, height, 0, 0, 1),
            SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, height, 0, 0, 1),
            SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightTop => new SKMatrix(0, -1, height, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, height, -1, 0, width, 0, 0, 1),
            SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, width, 0, 0, 1),
            _ => SKMatrix.Identity,
        };
}
