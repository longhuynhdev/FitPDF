namespace ImageMerger.Models;

/// <summary>Crop area as fractions (0–1) of the rotated image, so it applies at any decode scale.</summary>
public readonly record struct CropRect(double X, double Y, double Width, double Height)
{
    public static CropRect Full { get; } = new(0, 0, 1, 1);

    public bool IsFull => X <= 0 && Y <= 0 && Width >= 1 && Height >= 1;
}

/// <summary>
/// User edits applied after EXIF auto-orientation; the source file is never modified.
/// Rotation happens first and <see cref="Crop"/> is relative to the rotated image.
/// </summary>
public sealed record ImageEdit(int RotationDegrees, CropRect Crop)
{
    public static ImageEdit None { get; } = new(0, CropRect.Full);

    public bool IsNone => RotationDegrees == 0 && Crop.IsFull;

    /// <summary>Rotates clockwise by <paramref name="degrees"/> (a multiple of 90) and keeps the same part of the image.</summary>
    public ImageEdit Rotate(int degrees)
    {
        int quarterTurns = ((degrees / 90) % 4 + 4) % 4;
        CropRect crop = Crop;
        for (int i = 0; i < quarterTurns; i++)
        {
            // A point (x, y) of the old image lands at (1 - y, x) after a quarter turn clockwise.
            crop = new CropRect(1 - crop.Y - crop.Height, crop.X, crop.Height, crop.Width);
        }
        return new ImageEdit((RotationDegrees + quarterTurns * 90) % 360, crop);
    }

    public ImageEdit WithCrop(CropRect crop) => this with { Crop = crop };

    /// <summary>Size after rotation and crop, from the auto-oriented size.</summary>
    public (int Width, int Height) Apply(int width, int height)
    {
        (int w, int h) = RotationDegrees % 180 == 0 ? (width, height) : (height, width);
        PixelRect r = CropPixels(w, h);
        return (r.Width, r.Height);
    }

    internal readonly record struct PixelRect(int X, int Y, int Width, int Height);

    /// <summary>Crop in pixels of an image already rotated to <paramref name="width"/> × <paramref name="height"/>.</summary>
    internal PixelRect CropPixels(int width, int height)
    {
        int x = Math.Clamp((int)Math.Round(Crop.X * width), 0, width - 1);
        int y = Math.Clamp((int)Math.Round(Crop.Y * height), 0, height - 1);
        int right = Math.Clamp((int)Math.Round((Crop.X + Crop.Width) * width), x + 1, width);
        int bottom = Math.Clamp((int)Math.Round((Crop.Y + Crop.Height) * height), y + 1, height);
        return new PixelRect(x, y, right - x, bottom - y);
    }
}
