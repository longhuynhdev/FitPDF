using ImageMagick;
using ImageMerger.Models;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Writer;

namespace ImageMerger.Services.Export;

/// <summary>
/// Merges images (JPEG-compressed, one per page) and source PDFs (pages copied verbatim) into a single PDF.
/// </summary>
public sealed class PdfExporter
{
    private const double PointsPerPixel = 72.0 / 96.0;

    // Acrobat refuses pages larger than 200 inches (14400 pt).
    private const double MaxPageSizePoints = 14400;

    public Task<int> ExportAsync(
        IReadOnlyList<ImageSourceInfo> sources,
        string outputPath,
        ExportOptions options,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        return Task.Run(() => Export(sources, outputPath, options, progress, cancellationToken), cancellationToken);
    }

    private static int Export(
        IReadOnlyList<ImageSourceInfo> sources,
        string outputPath,
        ExportOptions options,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        int pageCount = 0;
        ExportFile.WriteAtomically(outputPath, tempPath =>
        {
            pageCount = 0;
            using var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None);

            // Keep source PDFs open until the output finishes writing.
            var openPdfs = new Dictionary<string, PdfDocument>(StringComparer.OrdinalIgnoreCase);
            try
            {
                // Stream pages directly to disk; Dispose() writes xref/trailer.
                // Do NOT call Build(): it buffers the entire file into a byte[] in RAM.
                using var builder = new PdfDocumentBuilder(stream, false, PdfWriterType.Default, 1.7, null);

                for (int i = 0; i < sources.Count; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    ImageSourceInfo source = sources[i];
                    if (SupportedFormats.IsPdf(source.Path))
                    {
                        PdfDocument pdf = OpenPdf(openPdfs, source.Path);
                        pageCount += AddPdfPages(builder, pdf, source.PageIndex, cancellationToken);
                    }
                    else
                    {
                        AddImagePage(builder, source, options);
                        pageCount++;
                    }

                    progress?.Report((i + 1) / (double)sources.Count);
                }
            }
            finally
            {
                foreach (PdfDocument pdf in openPdfs.Values) pdf.Dispose();
            }
        });
        return pageCount;
    }

    private static PdfDocument OpenPdf(Dictionary<string, PdfDocument> openPdfs, string path)
    {
        if (openPdfs.TryGetValue(path, out PdfDocument? pdf)) return pdf;
        try
        {
            pdf = PdfDocument.Open(path);
        }
        catch (Exception ex)
        {
            throw new InvalidDataException($"Không đọc được file PDF \"{Path.GetFileName(path)}\".", ex);
        }
        openPdfs.Add(path, pdf);
        return pdf;
    }

    private static int AddPdfPages(PdfDocumentBuilder builder, PdfDocument pdf, int? pageIndex, CancellationToken cancellationToken)
    {
        if (pageIndex is int index)
        {
            builder.AddPage(pdf, index + 1); // PdfPig uses 1-based page numbers
            return 1;
        }

        for (int pageNumber = 1; pageNumber <= pdf.NumberOfPages; pageNumber++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            builder.AddPage(pdf, pageNumber);
        }
        return pdf.NumberOfPages;
    }

    private static void AddImagePage(PdfDocumentBuilder builder, ImageSourceInfo source, ExportOptions options)
    {
        EncodedPage page = EncodePage(source, options);
        (double width, double height) = GetPageSize(page.PixelWidth, page.PixelHeight);

        PdfPageBuilder pdfPage = builder.AddPage(width, height);
        pdfPage.AddJpeg(page.Jpeg, new PdfRectangle(0, 0, width, height));
    }

    private sealed record EncodedPage(byte[] Jpeg, int PixelWidth, int PixelHeight);

    private static EncodedPage EncodePage(ImageSourceInfo source, ExportOptions options)
    {
        try
        {
            using MagickImage image = ExportImageLoader.Load(source, options.MaxWidth);
            ExportImageLoader.PrepareForJpeg(image);
            image.Quality = (uint)options.Quality;
            byte[] jpeg = image.ToByteArray(MagickFormat.Jpeg);
            return new EncodedPage(jpeg, (int)image.Width, (int)image.Height);
        }
        catch (Exception ex) when (ex is MagickException or IOException or UnauthorizedAccessException)
        {
            // The file may have been moved, deleted or corrupted after it was added to the list.
            throw new InvalidDataException($"Không đọc được ảnh \"{Path.GetFileName(source.Path)}\".", ex);
        }
    }

    private static (double Width, double Height) GetPageSize(int pixelWidth, int pixelHeight)
    {
        double width = pixelWidth * PointsPerPixel;
        double height = pixelHeight * PointsPerPixel;

        double scale = Math.Min(1.0, MaxPageSizePoints / Math.Max(width, height));
        return (width * scale, height * scale);
    }
}
