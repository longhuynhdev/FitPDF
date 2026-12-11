namespace ImageMerger.Models;

/// <summary>
/// Metadata for a merge source (no pixel data). Dimensions are after EXIF orientation and <paramref name="Edit"/>.
/// For PDFs, a <c>null</c> <paramref name="PageIndex"/> means the entire document.
/// </summary>
public sealed record ImageSourceInfo(
    string Path,
    int? PageIndex,
    int PixelWidth,
    int PixelHeight,
    int? PdfPageCount = null,
    ImageEdit? Edit = null);
