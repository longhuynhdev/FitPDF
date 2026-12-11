using ImageMagick;
using ImageMagick.Formats;
using ImageMerger.Models;

namespace ImageMerger.Services;

public sealed record ThumbnailResult(byte[] EncodedPng, int PixelWidth, int PixelHeight);

/// <summary>Generates PNG thumbnails via Magick.NET. Synchronous and CPU-bound; run inside <c>Task.Run</c>.</summary>
public sealed class ThumbnailService
{
    public const uint DefaultMaxSize = 240;

    /// <returns>Pixel size of the full auto-oriented image before <paramref name="edit"/>, not of the thumbnail.</returns>
    public ThumbnailResult CreateThumbnail(string path, uint maxSize, ImageEdit? edit, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        (int width, int height) = ImageHeader.ReadOrientedSize(path);

        // Hint target size so libjpeg decodes at reduced scale (1/2, 1/4, 1/8) for speed and lower RAM.
        var settings = new MagickReadSettings();
        uint hint = ImageEditor.DecodeHint(maxSize * 2, edit);
        settings.SetDefines(new JpegReadDefines { Size = new MagickGeometry(hint, hint) });

        cancellationToken.ThrowIfCancellationRequested();
        using var image = new MagickImage(path, settings);
        image.AutoOrient();
        ImageEditor.Apply(image, edit);
        image.Thumbnail(new MagickGeometry(maxSize, maxSize) { Greater = true });

        return new ThumbnailResult(image.ToByteArray(MagickFormat.Png), width, height);
    }
}
