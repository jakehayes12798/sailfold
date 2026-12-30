using SkiaSharp;

namespace Sailfold.Tests;

/// <summary>Synthetic pictures for upload tests.</summary>
internal static class TestImages
{
    /// <summary>A single-colour JPEG.</summary>
    /// <param name="width">The width in pixels.</param>
    /// <param name="height">The height in pixels.</param>
    /// <returns>The file's bytes.</returns>
    public static byte[] Jpeg(int width, int height) => Encode(width, height, SKEncodedImageFormat.Jpeg);

    /// <summary>A picture in the given format.</summary>
    /// <param name="width">The width in pixels.</param>
    /// <param name="height">The height in pixels.</param>
    /// <param name="format">The file format.</param>
    /// <param name="noise">Fill with fixed random noise, which does not compress, so the file is as large as a real photo.</param>
    /// <returns>The file's bytes.</returns>
    public static byte[] Encode(int width, int height, SKEncodedImageFormat format, bool noise = false)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.CornflowerBlue);
        if (noise)
        {
            var random = new Random(1);
            var pixels = new SKColor[width * height];
            for (var i = 0; i < pixels.Length; i++)
                pixels[i] = new SKColor((uint)random.Next() | 0xFF000000);
            bitmap.Pixels = pixels;
        }
        using var data = bitmap.Encode(format, 90);
        return data.ToArray();
    }
}
