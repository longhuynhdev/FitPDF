using System.Security.Cryptography;
using UglyToad.PdfPig.Core;

namespace ImageMerger.Services.PdfImages;

internal enum EmbeddedImageEncoding
{
    /// <summary>Stored as a JPEG file (DCTDecode); re-encoding loses quality a second time.</summary>
    Jpeg,

    /// <summary>Stored as lossless samples (Flate, LZW, uncompressed...).</summary>
    Raw,
}

/// <summary>
/// An image XObject in a source PDF that can be re-encoded as JPEG. <see cref="Fingerprint"/> identifies it by content
/// because PdfPig's writer sees copied streams without their source object numbers.
/// </summary>
internal sealed record EmbeddedImage(
    IndirectReference Reference,
    string Fingerprint,
    int OriginalBytes,
    int Width,
    int Height,
    int Components,
    EmbeddedImageEncoding Encoding)
{
    public static string ComputeFingerprint(ReadOnlySpan<byte> streamData) => Convert.ToHexString(SHA256.HashData(streamData));
}
