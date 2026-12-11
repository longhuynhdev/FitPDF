using ImageMagick;
using ImageMerger.Models;

namespace ImageMerger.Services.Export;

internal static class ExportImageLoader
{
    /// <summary>Loads, auto-orients, applies the user's edit, and downscales an image if wider than <paramref name="maxWidth"/>. Caller owns disposal.</summary>
    public static MagickImage Load(ImageSourceInfo source, int? maxWidth)
    {
        MagickSetup.Initialize();
        MagickImage? image = null;
        try
        {
            image = new MagickImage(source.Path);
            image.AutoOrient();
            ImageEditor.Apply(image, source.Edit);

            if (maxWidth is int limit && image.Width > limit)
            {
                image.Resize((uint)limit, 0); // 0 height preserves aspect ratio
            }
            return image;
        }
        catch (MagickException ex)
        {
            image?.Dispose();
            throw new SourceReadException(source.Path, isPdf: false, ex);
        }
    }

    /// <summary>Normalizes an image for JPEG encoding (shared with size estimation for identical output).</summary>
    public static void PrepareForJpeg(MagickImage image)
    {
        // Flatten transparency onto white instead of black.
        if (image.HasAlpha)
        {
            image.BackgroundColor = MagickColors.White;
            image.Alpha(AlphaAction.Remove);
        }

        // Convert CMYK/other color spaces to sRGB for PDF compatibility.
        if (image.ColorSpace is not ColorSpace.sRGB and not ColorSpace.Gray)
        {
            image.ColorSpace = ColorSpace.sRGB;
        }

        image.Strip(); // drop EXIF/metadata after AutoOrient
    }
}
