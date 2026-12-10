using System.Diagnostics;
using ImageMerger.Models;
using ImageMerger.Services.PdfImages;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Tokens;

namespace ImageMerger.Services.Export;

/// <summary>
/// Re-encodes images embedded in source PDF pages during export. A page's images are re-encoded just before PdfPig
/// copies the page; <see cref="ImageReplacingTokenWriter"/> then swaps each image stream as it is written.
/// The writer only sees copied streams without source object numbers, so images are matched by content fingerprint.
/// </summary>
internal sealed class PdfImageRecompressor(ExportOptions options, CancellationToken cancellationToken)
{
    private readonly Dictionary<PdfDocument, PdfImageCatalog?> _catalogs = new();

    // Null values mark images that were tried and keep their original data.
    private readonly Dictionary<string, EmbeddedImageReplacement?> _results = new(StringComparer.Ordinal);

    private int _replacedCount;
    private long _bytesBefore;
    private long _bytesAfter;

    /// <summary>Re-encodes the images of a 0-based page. Must run before the page is copied: PdfPig writes copied objects immediately.</summary>
    public void PreparePage(PdfDocument pdf, int pageIndex)
    {
        if (!_catalogs.TryGetValue(pdf, out PdfImageCatalog? catalog))
        {
            catalog = PdfImageCatalog.TryRead(pdf, cancellationToken);
            _catalogs[pdf] = catalog;
        }
        if (catalog is null || pageIndex >= catalog.PageCount) return;

        foreach (EmbeddedImage image in catalog.Pages[pageIndex])
        {
            if (_results.ContainsKey(image.Fingerprint)) continue;

            cancellationToken.ThrowIfCancellationRequested();
            _results[image.Fingerprint] = TryRecompress(pdf, image);
        }
    }

    private EmbeddedImageReplacement? TryRecompress(PdfDocument pdf, EmbeddedImage image)
    {
        try
        {
            EmbeddedImageReplacement? replacement = EmbeddedImageCodec.Recompress(pdf, image, options);
            if (replacement is not null)
            {
                _replacedCount++;
                _bytesBefore += image.OriginalBytes;
                _bytesAfter += replacement.Jpeg.Length;
            }
            return replacement;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // An unusual or damaged image is copied as-is rather than failing the whole export.
            Debug.WriteLine($"[PdfImages] Kept original image {image.Reference}: {ex.Message}");
            return null;
        }
    }

    /// <summary>Returns the re-encoded stream for a prepared image, or null to write <paramref name="stream"/> unchanged.</summary>
    public StreamToken? TryGetReplacement(StreamToken stream)
    {
        if (_replacedCount == 0) return null;

        DictionaryToken dictionary = stream.StreamDictionary;
        if (!dictionary.TryGet(NameToken.Subtype, out NameToken subtype) || subtype.Data != NameToken.Image.Data) return null;

        string fingerprint = EmbeddedImage.ComputeFingerprint(stream.Data.Span);
        if (!_results.TryGetValue(fingerprint, out EmbeddedImageReplacement? replacement) || replacement is null) return null;

        // Keys are copied from the source, so references inside (color space profile, metadata) already point to output objects.
        DictionaryToken replaced = dictionary
            .With(NameToken.Filter, NameToken.DctDecode)
            .Without(NameToken.DecodeParms)
            .Without("DL")
            .With(NameToken.Width, new NumericToken(replacement.Width))
            .With(NameToken.Height, new NumericToken(replacement.Height))
            .With(NameToken.BitsPerComponent, new NumericToken(8))
            .With(NameToken.Length, new NumericToken(replacement.Jpeg.Length));

        if (!replacement.KeepsColorSpace)
        {
            replaced = replaced.With(NameToken.ColorSpace, replacement.Components == 1 ? NameToken.Devicegray : NameToken.Devicergb);
        }

        return new StreamToken(replaced, replacement.Jpeg);
    }

    public void LogSummary()
    {
        if (_results.Count == 0) return;
        Debug.WriteLine(
            $"[PdfImages] Recompressed {_replacedCount}/{_results.Count} embedded images: {_bytesBefore} → {_bytesAfter} bytes " +
            $"(q={options.Quality}, maxWidth={options.MaxWidth?.ToString() ?? "original"})");
    }
}
