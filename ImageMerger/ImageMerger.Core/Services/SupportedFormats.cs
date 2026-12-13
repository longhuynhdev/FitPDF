namespace ImageMerger.Services;

public static class SupportedFormats
{
    public const string PdfExtension = ".pdf";

    public static IReadOnlyList<string> InputExtensions { get; } =
        (string[])[".png", ".jpg", ".jpeg", ".jfif", ".webp", ".avif", ".heic", ".heif", ".bmp", ".jxl", PdfExtension];

    public static bool IsSupportedInput(string path) =>
        InputExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    public static bool IsPdf(string path) =>
        string.Equals(Path.GetExtension(path), PdfExtension, StringComparison.OrdinalIgnoreCase);
}
