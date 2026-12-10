using System.Globalization;

namespace ImageMerger.Helpers;

/// <summary>
/// Formats file sizes using decimal units (1 MB = 1,000,000 bytes, matching upload portal limits
/// and ~5% stricter than binary MiB), with the current culture's decimal separator.
/// </summary>
public static class FileSizeFormatter
{
    public const long BytesPerMegabyte = 1_000_000;
    public const long BytesPerKilobyte = 1_000;

    public static string Format(long bytes) => bytes switch
    {
        >= BytesPerMegabyte => string.Format(CultureInfo.CurrentCulture, "{0:0.0} MB", bytes / (double)BytesPerMegabyte),
        >= BytesPerKilobyte => string.Format(CultureInfo.CurrentCulture, "{0:0} KB", bytes / (double)BytesPerKilobyte),
        _ => $"{bytes} B",
    };

    public static string FormatMegabytes(double megabytes) =>
        string.Format(CultureInfo.CurrentCulture, "{0:0.#} MB", megabytes);

    public static string FormatNumber(double value) =>
        value.ToString("0.##", CultureInfo.CurrentCulture);
}
