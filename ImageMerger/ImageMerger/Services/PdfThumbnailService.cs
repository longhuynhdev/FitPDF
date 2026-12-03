using Windows.Storage.Streams;

namespace ImageMerger.Services;

public sealed record PdfThumbnailResult(byte[] EncodedPng, int PageCount);

/// <summary>
/// Renders page 1 of a PDF to PNG using <c>Windows.Data.Pdf</c> (no Ghostscript required; Windows-only).
/// </summary>
public sealed class PdfThumbnailService
{
    public async Task<PdfThumbnailResult> CreatePdfThumbnailAsync(string path, uint maxSize, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var fileStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        Windows.Data.Pdf.PdfDocument pdf =
            await Windows.Data.Pdf.PdfDocument.LoadFromStreamAsync(fileStream.AsRandomAccessStream()).AsTask(cancellationToken);
        if (pdf.PageCount == 0) throw new InvalidDataException("File PDF không có trang nào.");

        using Windows.Data.Pdf.PdfPage page = pdf.GetPage(0);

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
        return new PdfThumbnailResult(png.ToArray(), (int)pdf.PageCount);
    }
}
