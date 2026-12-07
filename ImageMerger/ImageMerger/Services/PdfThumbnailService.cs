using Windows.Storage.Streams;

namespace ImageMerger.Services;

public sealed record PdfThumbnailResult(byte[] EncodedPng, int PageCount);

/// <summary>Rendered page plus its size in PDF points (1/72 inch).</summary>
public sealed record PdfPageRender(byte[] EncodedPng, double WidthPoints, double HeightPoints);

/// <summary>
/// Renders PDF pages to PNG using <c>Windows.Data.Pdf</c> (no Ghostscript required; Windows-only).
/// </summary>
public sealed class PdfThumbnailService
{
    // Windows.Data.Pdf reports page size in DIPs (1/96 inch).
    private const double PointsPerDip = 72.0 / 96.0;

    public async Task<PdfThumbnailResult> CreatePdfThumbnailAsync(string path, uint maxSize, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var fileStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        Windows.Data.Pdf.PdfDocument pdf = await LoadAsync(fileStream, cancellationToken);
        if (pdf.PageCount == 0) throw new InvalidDataException("File PDF không có trang nào.");

        PdfPageRender render = await RenderAsync(pdf, 0, maxSize, cancellationToken);
        return new PdfThumbnailResult(render.EncodedPng, (int)pdf.PageCount);
    }

    /// <param name="pageIndex">0-based.</param>
    public async Task<PdfPageRender> RenderPageAsync(string path, int pageIndex, uint maxSize, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var fileStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        Windows.Data.Pdf.PdfDocument pdf = await LoadAsync(fileStream, cancellationToken);
        return await RenderAsync(pdf, pageIndex, maxSize, cancellationToken);
    }

    private static async Task<Windows.Data.Pdf.PdfDocument> LoadAsync(FileStream fileStream, CancellationToken cancellationToken) =>
        await Windows.Data.Pdf.PdfDocument.LoadFromStreamAsync(fileStream.AsRandomAccessStream()).AsTask(cancellationToken);

    private static async Task<PdfPageRender> RenderAsync(
        Windows.Data.Pdf.PdfDocument pdf, int pageIndex, uint maxSize, CancellationToken cancellationToken)
    {
        using Windows.Data.Pdf.PdfPage page = pdf.GetPage((uint)pageIndex);

        double scale = maxSize / Math.Max(page.Size.Width, page.Size.Height);
        var options = new Windows.Data.Pdf.PdfPageRenderOptions
        {
            DestinationWidth = (uint)Math.Max(1, Math.Round(page.Size.Width * scale)),
            DestinationHeight = (uint)Math.Max(1, Math.Round(page.Size.Height * scale)),
        };

        using var output = new InMemoryRandomAccessStream();
        await page.RenderToStreamAsync(output, options).AsTask(cancellationToken);

        using var png = new MemoryStream();
        await output.AsStreamForRead().CopyToAsync(png, cancellationToken);
        return new PdfPageRender(png.ToArray(), page.Size.Width * PointsPerDip, page.Size.Height * PointsPerDip);
    }
}
