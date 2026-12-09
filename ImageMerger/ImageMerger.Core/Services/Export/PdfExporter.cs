using ImageMagick;
using ImageMerger.Models;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Writer;

namespace ImageMerger.Services.Export;

/// <summary>
/// Merges images (JPEG-compressed, one per page) and source PDFs into a single PDF. Source PDF pages keep their text
/// and vector content; their embedded images are re-encoded unless the settings are the sharpest.
/// </summary>
public sealed class PdfExporter
{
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
                PdfImageRecompressor? recompressor = options.RecompressesPdfImages
                    ? new PdfImageRecompressor(options, cancellationToken)
                    : null;

                // Stream pages directly to disk; Dispose() writes xref/trailer.
                // Do NOT call Build(): it buffers the entire file into a byte[] in RAM.
                using var builder = new PdfDocumentBuilder(
                    stream, false, PdfWriterType.Default, 1.7,
                    recompressor is null ? null : new ImageReplacingTokenWriter(recompressor));

                for (int i = 0; i < sources.Count; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    ImageSourceInfo source = sources[i];
                    if (SupportedFormats.IsPdf(source.Path))
                    {
                        PdfDocument pdf = OpenPdf(openPdfs, source.Path);
                        pageCount += AddPdfPages(builder, pdf, source.PageIndex, recompressor, cancellationToken);
                    }
                    else
                    {
                        AddImagePage(builder, source, options);
                        pageCount++;
                    }

                    progress?.Report((i + 1) / (double)sources.Count);
                }

                recompressor?.LogSummary();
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

    private static int AddPdfPages(
        PdfDocumentBuilder builder,
        PdfDocument pdf,
        int? pageIndex,
        PdfImageRecompressor? recompressor,
        CancellationToken cancellationToken)
    {
        if (pageIndex is int index)
        {
            AddPdfPage(builder, pdf, index, recompressor);
            return 1;
        }

        for (int i = 0; i < pdf.NumberOfPages; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            AddPdfPage(builder, pdf, i, recompressor);
        }
        return pdf.NumberOfPages;
    }

    private static void AddPdfPage(PdfDocumentBuilder builder, PdfDocument pdf, int pageIndex, PdfImageRecompressor? recompressor)
    {
        recompressor?.PreparePage(pdf, pageIndex);
        builder.AddPage(pdf, pageIndex + 1); // PdfPig uses 1-based page numbers
    }

    private static void AddImagePage(PdfDocumentBuilder builder, ImageSourceInfo source, ExportOptions options)
    {
        EncodedPage page = EncodePage(source, options);
        PageGeometry g = PageLayout.ForImage(page.PixelWidth, page.PixelHeight, options.PageMode);

        PdfPageBuilder pdfPage = builder.AddPage(g.PageWidth, g.PageHeight);
        pdfPage.AddJpeg(page.Jpeg, new PdfRectangle(g.ImageX, g.ImageY, g.ImageX + g.ImageWidth, g.ImageY + g.ImageHeight));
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
}
