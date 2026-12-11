using System.Collections.Concurrent;
using System.Diagnostics;
using ImageMagick;
using ImageMagick.Formats;
using ImageMerger.Models;
using ImageMerger.Services.Export;
using ImageMerger.Services.PdfImages;
using UglyToad.PdfPig;

namespace ImageMerger.Services.Compression;

/// <summary>
/// Estimates PDF size via cached downscaled samples (<see cref="SampleMaxSize"/> px):
/// <c>size ≈ Σ(bpp_i * outputPixels_i * scale_i^(-ScaleExponent)) + PDF overhead</c>.
/// Downscaled samples have higher detail density than full-size images, so <c>scale^(-ScaleExponent)</c>
/// corrects the overestimate. Images embedded in source PDFs are sampled the same way; the rest of a PDF
/// (text, fonts, untouched images) counts at its file size. Thread-safe across overlapping canceled estimates.
/// </summary>
public sealed class SampleSizeEstimator : ISizeEstimator
{
    public const uint SampleMaxSize = 512;

    // Provisional calibration exponent (0 = uncorrected); tune via "suggestedK" in Debug logs.
    internal const double ScaleExponent = 0.1;

    // Measured PdfPig per-page object/content/xref overhead (~560 B) and file header/trailer (~200 B).
    private const int PageOverheadBytes = 560;
    private const int FileOverheadBytes = 200;

    // Capped at 4: diminishing returns beyond 4 threads on 20×12 MP photos (1.6 s → 0.7 s).
    private static readonly int MaxParallelSamples = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);

    private readonly record struct SampleKey(string Path, int? PageIndex, ImageEdit? Edit);

    // Stores raw pixels instead of MagickImage so cache eviction needs no Dispose coordination across threads.
    // Gray samples stay 1 channel: a third of the memory, and the encoded JPEG is gray too.
    private sealed class Sample(byte[] pixels, bool isGray, int width, int height, int sourceWidth, int sourceHeight)
    {
        public byte[] Pixels { get; } = pixels;
        public bool IsGray { get; } = isGray;
        public int Width { get; } = width;
        public int Height { get; } = height;
        public int SourceWidth { get; } = sourceWidth;
        public int SourceHeight { get; } = sourceHeight;
        private ConcurrentDictionary<int, double> BytesPerPixelByQuality { get; } = new();

        public double BytesPerPixel(int quality) =>
            BytesPerPixelByQuality.GetOrAdd(quality, q => MeasureBytesPerPixel(this, q));
    }

    /// <summary>Recompressible images of one source PDF, sampled lazily for the pages actually selected.</summary>
    private sealed class PdfEntry(PdfImageCatalog catalog, long fileBytes)
    {
        public PdfImageCatalog Catalog { get; } = catalog;

        // Everything except recompressible images (text, fonts, other images), spread evenly over the pages.
        public double FixedBytesPerPage { get; } =
            Math.Max(0, fileBytes - catalog.UniqueImageBytes) / (double)Math.Max(1, catalog.PageCount);

        // Keyed by image fingerprint; null caches images that could not be decoded.
        public ConcurrentDictionary<string, Sample?> Samples { get; } = new(StringComparer.Ordinal);
    }

    /// <summary>0-based pages of one PDF used across all list items; null means every page.</summary>
    private sealed record PdfSelection(string Path, IReadOnlySet<int>? PageIndices);

    // Null entries cache unreadable files to avoid retrying decode on every estimate.
    private readonly ConcurrentDictionary<SampleKey, Sample?> _samples = new();

    // Keyed by path; null entries cache PDFs whose images cannot be read.
    private readonly ConcurrentDictionary<string, PdfEntry?> _pdfEntries = new(StringComparer.OrdinalIgnoreCase);

    public Task<SizeEstimate> EstimateAsync(
        IReadOnlyList<ImageSourceInfo> sources,
        ExportOptions options,
        CancellationToken cancellationToken)
    {
        return Task.Run(() => Estimate(sources, options, cancellationToken), cancellationToken);
    }

    private SizeEstimate Estimate(IReadOnlyList<ImageSourceInfo> sources, ExportOptions options, CancellationToken cancellationToken)
    {
        RemoveStaleEntries(sources);

        // Source PDFs need analysis only when their embedded images will be re-encoded.
        IReadOnlyList<PdfSelection> pdfSelections = options.RecompressesPdfImages ? SelectPdfPages(sources) : [];

        // Decode missing samples and measure bpp in parallel (1/8-scale decodes keep RAM low).
        // Each PDF is one work item because a PdfPig document is not thread-safe.
        var work = new List<Action>();
        foreach (ImageSourceInfo source in sources)
        {
            if (!SupportedFormats.IsPdf(source.Path)) work.Add(() => GetSample(source)?.BytesPerPixel(options.Quality));
        }
        foreach (PdfSelection selection in pdfSelections)
        {
            work.Add(() => PreparePdf(selection, options.Quality, cancellationToken));
        }

        var parallelOptions = new ParallelOptions
        {
            CancellationToken = cancellationToken,
            MaxDegreeOfParallelism = MaxParallelSamples,
        };
        Parallel.ForEach(work, parallelOptions, action => action());

        double corrected = FileOverheadBytes;
        double uncorrected = FileOverheadBytes;
        double weightedLogScale = 0;
        double totalWeight = 0;

        void AddEncoded(ImageEstimate estimate, double overheadBytes)
        {
            corrected += estimate.CorrectedBytes + overheadBytes;
            uncorrected += estimate.UncorrectedBytes + overheadBytes;
            weightedLogScale += estimate.UncorrectedBytes * Math.Log(estimate.Scale);
            totalWeight += estimate.UncorrectedBytes;
        }

        void AddFixed(double bytes)
        {
            corrected += bytes;
            uncorrected += bytes;
        }

        foreach (ImageSourceInfo source in sources)
        {
            if (SupportedFormats.IsPdf(source.Path))
            {
                // Recompressible images are added once per file below; everything else is copied as-is.
                AddFixed(options.RecompressesPdfImages && GetPdfEntry(source.Path) is PdfEntry entry
                    ? entry.FixedBytesPerPage * (source.PageIndex is null ? entry.Catalog.PageCount : 1)
                    : PdfBytes(source));
                continue;
            }

            Sample? sample = GetSample(source);
            if (sample is null) continue;

            AddEncoded(EstimateImage(sample, options), PageOverheadBytes);
        }

        // PdfPig writes an image shared by several selected pages of one file only once.
        foreach (PdfSelection selection in pdfSelections)
        {
            if (GetPdfEntry(selection.Path) is not PdfEntry entry) continue;

            foreach (EmbeddedImage image in entry.Catalog.ImagesOn(selection.PageIndices))
            {
                if (entry.Samples.TryGetValue(image.Fingerprint, out Sample? sample) && sample is not null)
                {
                    // Mirror the exporter: the original stays unless re-encoding is clearly smaller.
                    ImageEstimate estimate = EstimateImage(sample, options);
                    if (estimate.CorrectedBytes <= image.OriginalBytes * EmbeddedImageCodec.ReplaceRatio(image.Encoding))
                    {
                        AddEncoded(estimate, 0);
                        continue;
                    }
                }
                AddFixed(image.OriginalBytes);
            }
        }

        double typicalScale = totalWeight > 0 ? Math.Exp(weightedLogScale / totalWeight) : 1.0;
        return new SizeEstimate((long)corrected, (long)uncorrected, typicalScale);
    }

    private readonly record struct ImageEstimate(double CorrectedBytes, double UncorrectedBytes, double Scale);

    private static ImageEstimate EstimateImage(Sample sample, ExportOptions options)
    {
        double bytesPerPixel = sample.BytesPerPixel(options.Quality);

        (int width, int height) = OutputSize(sample.SourceWidth, sample.SourceHeight, options.MaxWidth);
        double outputPixels = (double)width * height;
        double scale = Math.Max(1.0, outputPixels / ((double)sample.Width * sample.Height));

        double imageBytes = bytesPerPixel * outputPixels;
        return new ImageEstimate(imageBytes * Math.Pow(scale, -ScaleExponent), imageBytes, scale);
    }

    private Sample? GetSample(ImageSourceInfo source) =>
        _samples.GetOrAdd(new SampleKey(source.Path, source.PageIndex, source.Edit), _ => CreateSample(source));

    private void RemoveStaleEntries(IReadOnlyList<ImageSourceInfo> sources)
    {
        var current = sources.Select(s => new SampleKey(s.Path, s.PageIndex, s.Edit)).ToHashSet();
        foreach (SampleKey key in _samples.Keys)
        {
            if (!current.Contains(key)) _samples.TryRemove(key, out _);
        }

        var currentPaths = sources.Select(s => s.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (string path in _pdfEntries.Keys)
        {
            if (!currentPaths.Contains(path)) _pdfEntries.TryRemove(path, out _);
        }
    }

    private static List<PdfSelection> SelectPdfPages(IReadOnlyList<ImageSourceInfo> sources) =>
        sources
            .Where(s => SupportedFormats.IsPdf(s.Path))
            .GroupBy(s => s.Path, StringComparer.OrdinalIgnoreCase)
            .Select(group => new PdfSelection(
                group.Key,
                group.Any(s => s.PageIndex is null) ? null : group.Select(s => s.PageIndex!.Value).ToHashSet()))
            .ToList();

    private PdfEntry? GetPdfEntry(string path) => _pdfEntries.TryGetValue(path, out PdfEntry? entry) ? entry : null;

    /// <summary>Reads the PDF's image catalog once, then samples images on the selected pages that have no sample yet.</summary>
    private void PreparePdf(PdfSelection selection, int quality, CancellationToken cancellationToken)
    {
        PdfDocument? pdf = null;
        bool openFailed = false;

        PdfDocument? Open()
        {
            if (pdf is null && !openFailed)
            {
                pdf = OpenPdf(selection.Path);
                openFailed = pdf is null;
            }
            return pdf;
        }

        try
        {
            if (!_pdfEntries.TryGetValue(selection.Path, out PdfEntry? entry))
            {
                entry = _pdfEntries.GetOrAdd(selection.Path, CreatePdfEntry(Open(), selection.Path, cancellationToken));
            }
            if (entry is null) return;

            foreach (EmbeddedImage image in entry.Catalog.ImagesOn(selection.PageIndices))
            {
                cancellationToken.ThrowIfCancellationRequested();
                Sample? sample = entry.Samples.GetOrAdd(image.Fingerprint, _ => CreatePdfSample(Open(), image));
                sample?.BytesPerPixel(quality);
            }
        }
        finally
        {
            pdf?.Dispose();
        }
    }

    private static PdfDocument? OpenPdf(string path)
    {
        try
        {
            return PdfDocument.Open(path);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Debug.WriteLine($"[SizeEstimate] Could not open PDF \"{path}\": {ex.Message}");
            return null;
        }
    }

    private static PdfEntry? CreatePdfEntry(PdfDocument? pdf, string path, CancellationToken cancellationToken)
    {
        if (pdf is null) return null;

        PdfImageCatalog? catalog = PdfImageCatalog.TryRead(pdf, cancellationToken);
        if (catalog is null) return null;

        try
        {
            return new PdfEntry(catalog, new FileInfo(path).Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static Sample? CreatePdfSample(PdfDocument? pdf, EmbeddedImage image)
    {
        if (pdf is null) return null;
        try
        {
            using MagickImage? decoded = EmbeddedImageCodec.Decode(pdf, image, SampleMaxSize);
            if (decoded is null) return null;

            decoded.Resize(new MagickGeometry(SampleMaxSize, SampleMaxSize) { Greater = true });
            bool isGray = image.Components == 1;
            byte[] pixels = decoded.ToByteArray(isGray ? MagickFormat.Gray : MagickFormat.Rgb);
            return new Sample(pixels, isGray, (int)decoded.Width, (int)decoded.Height, image.Width, image.Height);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Debug.WriteLine($"[SizeEstimate] Skipped PDF image {image.Reference}: {ex.Message}");
            return null;
        }
    }

    private static Sample? CreateSample(ImageSourceInfo source)
    {
        try
        {
            (int orientedWidth, int orientedHeight) = ImageHeader.ReadOrientedSize(source.Path);
            (int sourceWidth, int sourceHeight) = source.Edit?.Apply(orientedWidth, orientedHeight) ?? (orientedWidth, orientedHeight);

            // Hint exact SampleMaxSize so libjpeg decodes 12 MP photos at 1/8 scale (~2x faster than 2x hint).
            uint hint = ImageEditor.DecodeHint(SampleMaxSize, source.Edit);
            var settings = new MagickReadSettings();
            settings.SetDefines(new JpegReadDefines { Size = new MagickGeometry(hint, hint) });

            using var image = new MagickImage(source.Path, settings);
            image.AutoOrient();
            ImageEditor.Apply(image, source.Edit);
            image.Resize(new MagickGeometry(SampleMaxSize, SampleMaxSize) { Greater = true });
            ExportImageLoader.PrepareForJpeg(image);

            byte[] pixels = image.ToByteArray(MagickFormat.Rgb);
            return new Sample(pixels, isGray: false, (int)image.Width, (int)image.Height, sourceWidth, sourceHeight);
        }
        catch (Exception ex) when (ex is MagickException or IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"[SizeEstimate] Skipped \"{source.Path}\": {ex.Message}");
            return null;
        }
    }

    private static double MeasureBytesPerPixel(Sample sample, int quality)
    {
        MagickSetup.Initialize();
        var settings = new MagickReadSettings
        {
            Format = sample.IsGray ? MagickFormat.Gray : MagickFormat.Rgb,
            Width = (uint)sample.Width,
            Height = (uint)sample.Height,
        };
        using var image = new MagickImage(sample.Pixels, settings);
        image.Quality = (uint)quality;

        using var stream = new MemoryStream();
        image.Write(stream, MagickFormat.Jpeg);
        return stream.Length / ((double)sample.Width * sample.Height);
    }

    // Approximate PDF contribution as whole file or even split per page.
    private static double PdfBytes(ImageSourceInfo source)
    {
        long fileBytes;
        try
        {
            fileBytes = new FileInfo(source.Path).Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }

        return source.PageIndex is not null && source.PdfPageCount is int pageCount and > 0
            ? (double)fileBytes / pageCount
            : fileBytes;
    }

    private static (int Width, int Height) OutputSize(int width, int height, int? maxWidth)
    {
        if (maxWidth is int limit && width > limit)
        {
            return (limit, (int)Math.Round(height * (double)limit / width));
        }
        return (width, height);
    }
}
