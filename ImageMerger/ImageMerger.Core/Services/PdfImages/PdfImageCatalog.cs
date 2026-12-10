using System.Diagnostics;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Tokenization.Scanner;
using UglyToad.PdfPig.Tokens;

namespace ImageMerger.Services.PdfImages;

/// <summary>
/// Recompressible images per page of a source PDF. Walks the page tree and resource dictionaries directly:
/// <c>PdfDocument.GetPage</c> parses all page content (text included) and is far slower.
/// Includes images that are listed in resources but never drawn, because PdfPig copies those too.
/// </summary>
internal sealed class PdfImageCatalog
{
    // Small images (icons, logos) save little and are the first to show JPEG artifacts.
    private const int MinOriginalBytes = 20_000;

    // Decoded samples are held in managed memory; leave pathological sizes untouched rather than run out.
    private const long MaxDecodedBytes = 200_000_000;

    private const int MaxDepth = 32;

    private static readonly HashSet<string> LosslessFilters = new(StringComparer.Ordinal)
    {
        "FlateDecode", "Fl", "LZWDecode", "LZW", "RunLengthDecode", "RL",
        "ASCII85Decode", "A85", "ASCIIHexDecode", "AHx",
    };

    private readonly IPdfTokenScanner _scanner;
    private readonly Dictionary<IndirectReference, EmbeddedImage?> _imagesByReference = new();
    private readonly HashSet<IndirectReference> _visitedNodes = [];
    private readonly List<IReadOnlyList<EmbeddedImage>> _pages = [];

    private PdfImageCatalog(IPdfTokenScanner scanner) => _scanner = scanner;

    /// <summary>Images on each 0-based page.</summary>
    public IReadOnlyList<IReadOnlyList<EmbeddedImage>> Pages => _pages;

    public int PageCount => _pages.Count;

    /// <summary>Total stream size of all distinct recompressible images in the file.</summary>
    public long UniqueImageBytes { get; private set; }

    /// <summary>Returns null when the page tree cannot be read reliably; callers then copy the pages as they are.</summary>
    public static PdfImageCatalog? TryRead(PdfDocument pdf, CancellationToken cancellationToken)
    {
        var catalog = new PdfImageCatalog(pdf.Structure.TokenScanner);
        try
        {
            if (catalog.Resolve(pdf.Structure.Catalog.CatalogDictionary, "Pages") is not DictionaryToken root) return null;
            catalog.WalkPageTree(root, [], 0, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Debug.WriteLine($"[PdfImages] Could not read page tree: {ex.Message}");
            return null;
        }

        // PdfPig may repair a broken page tree and number pages differently; touching another page's images is worse than skipping.
        if (catalog.PageCount != pdf.NumberOfPages) return null;

        catalog.UniqueImageBytes = catalog.ImagesOn(null).Sum(image => (long)image.OriginalBytes);
        return catalog;
    }

    /// <summary>Distinct images on the given 0-based pages (all pages when <paramref name="pageIndices"/> is null).</summary>
    public IEnumerable<EmbeddedImage> ImagesOn(IReadOnlySet<int>? pageIndices)
    {
        IEnumerable<int> pages = pageIndices?.Where(i => i >= 0 && i < _pages.Count) ?? Enumerable.Range(0, _pages.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (int page in pages)
        {
            foreach (EmbeddedImage image in _pages[page])
            {
                if (seen.Add(image.Fingerprint)) yield return image;
            }
        }
    }

    private void WalkPageTree(DictionaryToken node, IReadOnlyList<DictionaryToken> inheritedResources, int depth, CancellationToken cancellationToken)
    {
        if (depth > MaxDepth) throw new InvalidDataException("Page tree is too deep.");

        // Merge rather than override inherited resources: PdfPig's copy merges them too, so every image it writes is covered.
        IReadOnlyList<DictionaryToken> resources = inheritedResources;
        if (Resolve(node, "Resources") is DictionaryToken own)
        {
            resources = [.. inheritedResources, own];
        }

        if (Resolve(node, "Kids") is ArrayToken kids)
        {
            foreach (IToken kid in kids.Data)
            {
                if (kid is IndirectReferenceToken reference && !_visitedNodes.Add(reference.Data)) continue;
                if (Resolve(kid) is DictionaryToken child) WalkPageTree(child, resources, depth + 1, cancellationToken);
            }
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();
        var images = new List<EmbeddedImage>();
        var seen = new HashSet<IndirectReference>();
        foreach (DictionaryToken dictionary in resources)
        {
            CollectImages(dictionary, images, seen, 0);
        }
        _pages.Add(images);
    }

    private void CollectImages(DictionaryToken resources, List<EmbeddedImage> images, HashSet<IndirectReference> seen, int depth)
    {
        if (depth > MaxDepth || Resolve(resources, "XObject") is not DictionaryToken xObjects) return;

        foreach (IToken value in xObjects.Data.Values)
        {
            // XObjects are always indirect streams; the reference also stops form cycles.
            if (value is not IndirectReferenceToken reference || !seen.Add(reference.Data)) continue;

            try
            {
                if (Resolve(value) is not StreamToken stream) continue;

                switch (Name(stream.StreamDictionary, "Subtype"))
                {
                    case "Image":
                        if (Describe(reference.Data, stream) is EmbeddedImage image) images.Add(image);
                        break;
                    case "Form" when Resolve(stream.StreamDictionary, "Resources") is DictionaryToken formResources:
                        CollectImages(formResources, images, seen, depth + 1);
                        break;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // One damaged object only means that image is copied as-is.
                Debug.WriteLine($"[PdfImages] Skipped object {reference.Data}: {ex.Message}");
            }
        }
    }

    private EmbeddedImage? Describe(IndirectReference reference, StreamToken stream)
    {
        if (!_imagesByReference.TryGetValue(reference, out EmbeddedImage? image))
        {
            image = CreateImage(reference, stream);
            _imagesByReference[reference] = image;
        }
        return image;
    }

    private EmbeddedImage? CreateImage(IndirectReference reference, StreamToken stream)
    {
        DictionaryToken dictionary = stream.StreamDictionary;

        // Masks, inverted decode arrays and external data change how samples map to the page; leave those images alone.
        if (Resolve(dictionary, "ImageMask") is BooleanToken { Data: true }) return null;
        if (dictionary.Data.ContainsKey("Mask") || dictionary.Data.ContainsKey("SMask") || dictionary.Data.ContainsKey("F")) return null;
        if (!IsDefaultDecode(Resolve(dictionary, "Decode"))) return null;
        if (Int(dictionary, "BitsPerComponent") != 8) return null;

        int width = Int(dictionary, "Width") ?? 0;
        int height = Int(dictionary, "Height") ?? 0;
        int components = ComponentCount(Resolve(dictionary, "ColorSpace"));
        EmbeddedImageEncoding? encoding = EncodingOf(dictionary);
        int originalBytes = stream.Data.Length;

        if (width <= 0 || height <= 0 || components == 0 || encoding is null) return null;
        if (originalBytes < MinOriginalBytes || (long)width * height * components > MaxDecodedBytes) return null;

        return new EmbeddedImage(
            reference,
            EmbeddedImage.ComputeFingerprint(stream.Data.Span),
            originalBytes,
            width,
            height,
            components,
            encoding.Value);
    }

    // Gray and RGB only: CMYK JPEGs in PDFs are often stored inverted, and indexed or spot colors need their palette.
    private int ComponentCount(IToken? colorSpace)
    {
        switch (colorSpace)
        {
            case NameToken name:
                return DeviceComponents(name.Data);
            case ArrayToken array when array.Data.Count > 0 && Resolve(array.Data[0]) is NameToken family:
                return family.Data switch
                {
                    "CalGray" => 1,
                    "CalRGB" => 3,
                    "ICCBased" => array.Data.Count > 1
                        && Resolve(array.Data[1]) is StreamToken profile
                        && Int(profile.StreamDictionary, "N") is (1 or 3) and int count ? count : 0,
                    _ => DeviceComponents(family.Data),
                };
            default:
                return 0;
        }
    }

    private static int DeviceComponents(string name) => name switch
    {
        "DeviceGray" or "G" => 1,
        "DeviceRGB" or "RGB" => 3,
        _ => 0,
    };

    private EmbeddedImageEncoding? EncodingOf(DictionaryToken dictionary)
    {
        List<string>? filters = Resolve(dictionary, "Filter") switch
        {
            null => [],
            NameToken name => [name.Data],
            ArrayToken array => NamesOf(array),
            _ => null,
        };

        if (filters is ["DCTDecode" or "DCT"])
        {
            // DCT decode parameters (ColorTransform) override the JPEG's own color handling.
            return dictionary.Data.ContainsKey("DecodeParms") ? null : EmbeddedImageEncoding.Jpeg;
        }

        if (filters is null || !filters.All(LosslessFilters.Contains)) return null;
        return HasPngOrNoPredictor(dictionary) ? EmbeddedImageEncoding.Raw : null;
    }

    // PNG predictors (10-15) are well supported by PdfPig's Flate decoder; the rarer TIFF predictor is not worth the risk.
    private bool HasPngOrNoPredictor(DictionaryToken dictionary)
    {
        IToken? parms = Resolve(dictionary, "DecodeParms");
        IEnumerable<IToken?> entries = parms is ArrayToken array ? array.Data.Select(item => Resolve(item)) : [parms];
        foreach (IToken? entry in entries)
        {
            if (entry is DictionaryToken parameters && Int(parameters, "Predictor") is int predictor && predictor is not (1 or (>= 10 and <= 15)))
            {
                return false;
            }
        }
        return true;
    }

    private List<string>? NamesOf(ArrayToken array)
    {
        var names = new List<string>(array.Data.Count);
        foreach (IToken item in array.Data)
        {
            if (Resolve(item) is not NameToken name) return null;
            names.Add(name.Data);
        }
        return names;
    }

    private bool IsDefaultDecode(IToken? decode)
    {
        if (decode is null) return true;
        if (decode is not ArrayToken array) return false;

        for (int i = 0; i < array.Data.Count; i++)
        {
            if (Resolve(array.Data[i]) is not NumericToken number || number.Data != i % 2) return false;
        }
        return true;
    }

    private IToken? Resolve(IToken? token)
    {
        for (int hop = 0; hop < 4 && token is IndirectReferenceToken reference; hop++)
        {
            token = _scanner.Get(reference.Data)?.Data;
        }
        return token is IndirectReferenceToken ? null : token;
    }

    private IToken? Resolve(DictionaryToken dictionary, string key) =>
        dictionary.Data.TryGetValue(key, out IToken? value) ? Resolve(value) : null;

    private int? Int(DictionaryToken dictionary, string key) => Resolve(dictionary, key) is NumericToken number ? number.Int : null;

    private string? Name(DictionaryToken dictionary, string key) => (Resolve(dictionary, key) as NameToken)?.Data;
}
