namespace ImageMerger.Models;

/// <summary>
/// An input file could not be read during export. Carries the path so the app can name the file
/// in the user's language; the message stays English because it only reaches logs.
/// </summary>
public sealed class SourceReadException(string path, bool isPdf, Exception innerException)
    : Exception(isPdf ? "Cannot read the PDF file." : "Cannot read the image file.", innerException)
{
    public string SourcePath { get; } = path;

    public bool IsPdf { get; } = isPdf;
}
