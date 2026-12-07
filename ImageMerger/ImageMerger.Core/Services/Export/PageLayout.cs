using ImageMerger.Models;

namespace ImageMerger.Services.Export;

/// <summary>Page size and image placement in PDF points. Image Y is measured from the bottom edge, as in PDF.</summary>
public readonly record struct PageGeometry(
    double PageWidth,
    double PageHeight,
    double ImageX,
    double ImageY,
    double ImageWidth,
    double ImageHeight);

/// <summary>
/// Decides page geometry. Except in <see cref="PageMode.Original"/>, only the aspect ratio matters:
/// pixel count says how sharp an image is, not how large it should appear.
/// Shared by the exporter and the in-app preview so both always agree.
/// </summary>
public static class PageLayout
{
    public const double A4ShortSide = 595.28;
    public const double A4LongSide = 841.89;

    private const double A4Margin = 28.35; // 1 cm

    // Acrobat refuses pages larger than 200 inches (14400 pt).
    private const double MaxPageSize = 14400;

    private const double PointsPerPixel = 72.0 / 96.0;

    public static PageGeometry ForImage(int pixelWidth, int pixelHeight, PageMode mode)
    {
        // Dimensions are unknown while a thumbnail is still loading; assume a portrait page.
        if (pixelWidth <= 0 || pixelHeight <= 0)
        {
            pixelWidth = (int)A4ShortSide;
            pixelHeight = (int)A4LongSide;
        }

        return mode switch
        {
            PageMode.A4 => FitInA4(pixelWidth, pixelHeight),
            PageMode.Original => FullPage(pixelWidth * PointsPerPixel, pixelHeight * PointsPerPixel),
            _ => FullPage(A4ShortSide, A4ShortSide * pixelHeight / pixelWidth),
        };
    }

    private static PageGeometry FitInA4(int pixelWidth, int pixelHeight)
    {
        bool landscape = pixelWidth > pixelHeight;
        double pageWidth = landscape ? A4LongSide : A4ShortSide;
        double pageHeight = landscape ? A4ShortSide : A4LongSide;

        // Small images are scaled up too, so every page looks equally full.
        double scale = Math.Min(
            (pageWidth - 2 * A4Margin) / pixelWidth,
            (pageHeight - 2 * A4Margin) / pixelHeight);
        double imageWidth = pixelWidth * scale;
        double imageHeight = pixelHeight * scale;

        return new PageGeometry(
            pageWidth,
            pageHeight,
            (pageWidth - imageWidth) / 2,
            (pageHeight - imageHeight) / 2,
            imageWidth,
            imageHeight);
    }

    private static PageGeometry FullPage(double width, double height)
    {
        // Very tall screenshots or huge photos would exceed the page limit; shrink the whole page instead.
        double scale = Math.Min(1.0, MaxPageSize / Math.Max(width, height));
        width *= scale;
        height *= scale;

        return new PageGeometry(width, height, 0, 0, width, height);
    }
}
