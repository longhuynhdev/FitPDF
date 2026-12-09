using UglyToad.PdfPig.Tokens;
using UglyToad.PdfPig.Writer;

namespace ImageMerger.Services.Export;

/// <summary>
/// PdfPig passes every object it copies through the token writer, so swapping image streams here changes the output
/// without re-implementing its page copy. <see cref="TokenWriter.WriteStream"/> is PdfPig's extension point for this.
/// </summary>
internal sealed class ImageReplacingTokenWriter(PdfImageRecompressor recompressor) : TokenWriter
{
    protected override void WriteStream(StreamToken streamToken, Stream outputStream) =>
        base.WriteStream(recompressor.TryGetReplacement(streamToken) ?? streamToken, outputStream);
}
