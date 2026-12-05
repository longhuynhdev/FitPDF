namespace ImageMerger.Services.PhoneReceive;

/// <summary>Sanitizes untrusted client-supplied filenames before writing to disk.</summary>
public static class FileNameSanitizer
{
    private const int MaxLength = 100;
    private const string Fallback = "anh";

    // Windows reserved device names are invalid even with extensions (e.g. CON.jpg).
    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public static string Sanitize(string? name)
    {
        // Strip directory segments to prevent path traversal.
        string result = Path.GetFileName(name ?? "");

        char[] invalid = Path.GetInvalidFileNameChars();
        result = string.Concat(result.Select(c => invalid.Contains(c) ? '_' : c));

        // Windows disallows trailing spaces or dots.
        result = result.Trim().TrimEnd('.');

        if (result.Length > MaxLength)
        {
            string extension = Path.GetExtension(result);
            if (extension.Length > 10) extension = "";
            result = Path.GetFileNameWithoutExtension(result)[..(MaxLength - extension.Length)] + extension;
        }

        if (result.Length == 0 || result.All(c => c == '.')) return Fallback;

        return ReservedNames.Contains(Path.GetFileNameWithoutExtension(result)) ? "_" + result : result;
    }
}
