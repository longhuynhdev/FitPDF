using System.Collections.Concurrent;
using System.Diagnostics;
using ImageMagick;
using ImageMagick.Formats;
using ImageMerger.Models;
using ImageMerger.Services.Export;

namespace ImageMerger.Services.Compression;

/// <summary>
/// Estimates PDF size via cached downscaled samples (<see cref="SampleMaxSize"/> px):
/// <c>size ≈ Σ(bpp_i * outputPixels_i * scale_i^(-ScaleExponent)) + PDF overhead</c>.
/// Downscaled samples have higher detail density than full-size images, so <c>scale^(-ScaleExponent)</c>
/// corrects the overestimate. Thread-safe across overlapping canceled estimates.
/// </summary>
public sealed class SampleSizeEstimator : ISizeEstimator
{
    public const uint SampleMaxSize = 512;

    // Provisional calibration exponent (0 = uncorrected); tune via "k gợi ý" in Debug logs.
    internal const double ScaleExponent = 0.1;

    // Measured PdfPig per-page object/content/xref overhead (~560 B) and file header/trailer (~200 B).
    private const int PageOverheadBytes = 560;
    private const int FileOverheadBytes = 200;

    // Capped at 4: diminishing returns beyond 4 threads on 20×12 MP photos (1.6 s → 0.7 s).
    private static readonly int MaxParallelSamples = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);

    private readonly record struct SampleKey(string Path, int? PageIndex);

    // Stores raw RGB bytes instead of MagickImage so cache eviction needs no Dispose coordination across threads.
    private sealed class Sample(byte[] rgbPixels, int width, int height, int sourceWidth, int sourceHeight)
    {
        public byte[] RgbPixels { get; } = rgbPixels;
        public int Width { get; } = width;
        public int Height { get; } = height;
        public int SourceWidth { get; } = sourceWidth;
        public int SourceHeight { get; } = sourceHeight;
        public ConcurrentDictionary<int, double> BytesPerPixelByQuality { get; } = new();
    }

    // Null entries cache unreadable files to avoid retrying decode on every estimate.
    private readonly ConcurrentDictionary<SampleKey, Sample?> _samples = new();

    public Task<SizeEstimate> EstimateAsync(
        IReadOnlyList<ImageSourceInfo> sources,
        ExportOptions options,
        CancellationToken cancellationToken)
    {
        return Task.Run(() => Estimate(sources, options, cancellationToken), cancellationToken);
    }

    private SizeEstimate Estimate(IReadOnlyList<ImageSourceInfo> sources, ExportOptions options, CancellationToken cancellationToken)
    {
        RemoveStaleSamples(sources);

        // Decode missing samples and measure bpp in parallel (1/8-scale decodes keep RAM low).
        var parallelOptions = new ParallelOptions
        {
            CancellationToken = cancellationToken,
            MaxDegreeOfParallelism = MaxParallelSamples,
        };
        Parallel.ForEach(sources, parallelOptions, source =>
        {
            if (SupportedFormats.IsPdf(source.Path)) return;
            Sample? sample = GetSample(source);
            sample?.BytesPerPixelByQuality.GetOrAdd(options.Quality, quality => MeasureBytesPerPixel(sample, quality));
        });

        double corrected = FileOverheadBytes;
        double uncorrected = FileOverheadBytes;
        double weightedLogScale = 0;
        double totalWeight = 0;

        foreach (ImageSourceInfo source in sources)
        {
            if (SupportedFormats.IsPdf(source.Path))
            {
                // Source PDFs are copied verbatim regardless of compression settings.
                double pdfBytes = PdfBytes(source);
                corrected += pdfBytes;
                uncorrected += pdfBytes;
                continue;
            }

            Sample? sample = GetSample(source);
            if (sample is null) continue;

            double bytesPerPixel = sample.BytesPerPixelByQuality.GetOrAdd(
                options.Quality, quality => MeasureBytesPerPixel(sample, quality));

            (int width, int height) = OutputSize(sample.SourceWidth, sample.SourceHeight, options.MaxWidth);
            double outputPixels = (double)width * height;
            double scale = Math.Max(1.0, outputPixels / ((double)sample.Width * sample.Height));

            double imageBytes = bytesPerPixel * outputPixels;
            uncorrected += imageBytes + PageOverheadBytes;
            corrected += imageBytes * Math.Pow(scale, -ScaleExponent) + PageOverheadBytes;

            weightedLogScale += imageBytes * Math.Log(scale);
            totalWeight += imageBytes;
        }

        double typicalScale = totalWeight > 0 ? Math.Exp(weightedLogScale / totalWeight) : 1.0;
        return new SizeEstimate((long)corrected, (long)uncorrected, typicalScale);
    }

    private Sample? GetSample(ImageSourceInfo source) =>
        _samples.GetOrAdd(new SampleKey(source.Path, source.PageIndex), _ => CreateSample(source));

    private void RemoveStaleSamples(IReadOnlyList<ImageSourceInfo> sources)
    {
        var current = sources.Select(s => new SampleKey(s.Path, s.PageIndex)).ToHashSet();
        foreach (SampleKey key in _samples.Keys)
        {
            if (!current.Contains(key)) _samples.TryRemove(key, out _);
        }
    }

    private static Sample? CreateSample(ImageSourceInfo source)
    {
        try
        {
            (int sourceWidth, int sourceHeight) = ImageHeader.ReadOrientedSize(source.Path);

            // Hint exact SampleMaxSize so libjpeg decodes 12 MP photos at 1/8 scale (~2x faster than 2x hint).
            var settings = new MagickReadSettings();
            settings.SetDefines(new JpegReadDefines { Size = new MagickGeometry(SampleMaxSize, SampleMaxSize) });

            using var image = new MagickImage(source.Path, settings);
            image.AutoOrient();
            image.Resize(new MagickGeometry(SampleMaxSize, SampleMaxSize) { Greater = true });
            ExportImageLoader.PrepareForJpeg(image);

            byte[] pixels = image.ToByteArray(MagickFormat.Rgb);
            return new Sample(pixels, (int)image.Width, (int)image.Height, sourceWidth, sourceHeight);
        }
        catch (Exception ex) when (ex is MagickException or IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"[SizeEstimate] Bỏ qua \"{source.Path}\": {ex.Message}");
            return null;
        }
    }

    private static double MeasureBytesPerPixel(Sample sample, int quality)
    {
        MagickSetup.Initialize();
        var settings = new MagickReadSettings
        {
            Format = MagickFormat.Rgb,
            Width = (uint)sample.Width,
            Height = (uint)sample.Height,
        };
        using var image = new MagickImage(sample.RgbPixels, settings);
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
