using ImageMagick;
using ImageMerger.Models;

namespace ImageMerger.Services;

/// <summary>Applies <see cref="ImageEdit"/> the same way for thumbnails, size samples and export.</summary>
public static class ImageEditor
{
    /// <summary>Call right after <c>AutoOrient()</c>.</summary>
    public static void Apply(MagickImage image, ImageEdit? edit)
    {
        if (edit is null || edit.IsNone) return;

        if (edit.RotationDegrees != 0) image.Rotate(edit.RotationDegrees);

        if (!edit.Crop.IsFull)
        {
            ImageEdit.PixelRect r = edit.CropPixels((int)image.Width, (int)image.Height);
            image.Crop(new MagickGeometry(r.X, r.Y, (uint)r.Width, (uint)r.Height));
            // Crop keeps the old canvas offset, which some encoders write out as a shifted page.
            image.ResetPage();
        }
    }

    /// <summary>
    /// Scales a JPEG decode-size hint so a small crop is still decoded at enough resolution.
    /// </summary>
    public static uint DecodeHint(uint size, ImageEdit? edit)
    {
        if (edit is null || edit.Crop.IsFull) return size;

        double fraction = Math.Max(0.05, Math.Min(edit.Crop.Width, edit.Crop.Height));
        return (uint)Math.Ceiling(size / fraction);
    }
}
