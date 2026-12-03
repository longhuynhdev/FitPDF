using ImageMagick;
using ImageMagick.Formats;

namespace ImageMerger.Services;

public sealed record ThumbnailResult(byte[] EncodedPng, int PixelWidth, int PixelHeight);

/// <summary>Generates PNG thumbnails via Magick.NET. Synchronous and CPU-bound; run inside <c>Task.Run</c>.</summary>
public sealed class ThumbnailService
{
    public const uint DefaultMaxSize = 240;

    public ThumbnailResult CreateThumbnail(string path, uint maxSize, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        (int width, int height) = ImageHeader.ReadOrientedSize(path);

        // Hint target size so libjpeg decodes at reduced scale (1/2, 1/4, 1/8) for speed and lower RAM.
        var settings = new MagickReadSettings();
        settings.SetDefines(new JpegReadDefines { Size = new MagickGeometry(maxSize * 2, maxSize * 2) });

        cancellationToken.ThrowIfCancellationRequested();
        using var image = new MagickImage(path, settings);
        image.AutoOrient();
        image.Thumbnail(new MagickGeometry(maxSize, maxSize) { Greater = true });

        return new ThumbnailResult(image.ToByteArray(MagickFormat.Png), width, height);
    }
}
