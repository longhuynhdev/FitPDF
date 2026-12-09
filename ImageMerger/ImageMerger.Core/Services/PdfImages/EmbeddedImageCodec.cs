using ImageMagick;
using ImageMagick.Formats;
using ImageMerger.Models;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Tokens;

namespace ImageMerger.Services.PdfImages;

/// <summary>Re-encoded image data; <paramref name="KeepsColorSpace"/> is false when the JPEG's component count differs from the original.</summary>
internal sealed record EmbeddedImageReplacement(byte[] Jpeg, int Width, int Height, int Components, bool KeepsColorSpace);

/// <summary>Decodes embedded PDF images with Magick.NET and re-encodes them as JPEG. Shared by export and size estimation.</summary>
internal static class EmbeddedImageCodec
{
    // A JPEG loses quality again on every re-encode, so it must at least shrink clearly.
    private const double JpegReplaceRatio = 0.9;

    // Lossless sources must halve: screenshots and diagrams already compress well losslessly and blur as JPEG,
    // while scans and photos shrink many times over.
    private const double RawReplaceRatio = 0.5;

    /// <summary>Largest re-encoded size, as a fraction of the original stream, that is worth swapping in.</summary>
    public static double ReplaceRatio(EmbeddedImageEncoding encoding) =>
        encoding == EmbeddedImageEncoding.Jpeg ? JpegReplaceRatio : RawReplaceRatio;

    /// <summary>
    /// Decodes the image pixels; null if the stream does not match its dictionary. EXIF orientation is ignored
    /// on purpose, as PDF viewers ignore it. Caller owns disposal.
    /// </summary>
    public static MagickImage? Decode(PdfDocument pdf, EmbeddedImage image, uint? jpegSizeHint = null)
    {
        if (pdf.Structure.GetObject(image.Reference)?.Data is not StreamToken stream) return null;

        MagickSetup.Initialize();
        if (image.Encoding == EmbeddedImageEncoding.Jpeg)
        {
            var jpegSettings = new MagickReadSettings { Format = MagickFormat.Jpeg };
            if (jpegSizeHint is uint hint)
            {
                // Lets libjpeg decode at 1/2, 1/4 or 1/8 scale, as for photo samples.
                jpegSettings.SetDefines(new JpegReadDefines { Size = new MagickGeometry(hint, hint) });
            }
            return new MagickImage(stream.Data.ToArray(), jpegSettings);
        }

        Memory<byte> samples = stream.Decode(pdf.Structure.FilterProvider, pdf.Structure.TokenScanner);
        int expectedBytes = image.Width * image.Height * image.Components;
        if (samples.Length < expectedBytes) return null;

        var rawSettings = new MagickReadSettings
        {
            Format = image.Components == 1 ? MagickFormat.Gray : MagickFormat.Rgb,
            Width = (uint)image.Width,
            Height = (uint)image.Height,
        };
        return new MagickImage(samples[..expectedBytes].ToArray(), rawSettings);
    }

    /// <summary>Re-encodes with the export settings; null when the result is not clearly smaller than the original.</summary>
    public static EmbeddedImageReplacement? Recompress(PdfDocument pdf, EmbeddedImage image, ExportOptions options)
    {
        using MagickImage? decoded = Decode(pdf, image);
        if (decoded is null) return null;

        if (options.MaxWidth is int limit && decoded.Width > limit)
        {
            decoded.Resize((uint)limit, 0); // 0 height preserves aspect ratio
        }
        decoded.Strip();
        decoded.Quality = (uint)options.Quality;
        byte[] jpeg = decoded.ToByteArray(MagickFormat.Jpeg);

        if (jpeg.Length > image.OriginalBytes * ReplaceRatio(image.Encoding)) return null;

        // ImageMagick writes a 1-component JPEG when the content looks gray, so the PDF color space must follow the file.
        int? components = JpegHeader.ReadComponentCount(jpeg);
        if (components is not (1 or 3)) return null;

        return new EmbeddedImageReplacement(
            jpeg,
            (int)decoded.Width,
            (int)decoded.Height,
            components.Value,
            KeepsColorSpace: components == image.Components);
    }
}
