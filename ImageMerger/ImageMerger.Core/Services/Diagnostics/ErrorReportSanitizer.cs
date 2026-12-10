using System.Text.RegularExpressions;

namespace ImageMerger.Services.Diagnostics;

/// <summary>
/// Removes personal data (file paths, user and machine names) from error text before it is stored,
/// because users' files are often ID cards and contracts named after their owner.
/// </summary>
public static partial class ErrorReportSanitizer
{
    public static string Sanitize(string text, string? userName, string? machineName)
    {
        // Paths go first: a user name inside a path disappears with the path.
        string result = AbsolutePath().Replace(text, match => $"<path>{match.Groups["ext"].Value}");
        result = ReplaceWord(result, userName, "<user>");
        result = ReplaceWord(result, machineName, "<machine>");
        return result;
    }

    // Names shorter than 3 characters would replace fragments of ordinary words.
    private static string ReplaceWord(string text, string? word, string replacement) =>
        string.IsNullOrWhiteSpace(word) || word.Length < 3
            ? text
            : Regex.Replace(text, $@"\b{Regex.Escape(word)}\b", replacement, RegexOptions.IgnoreCase);

    // Drive (C:\...) or UNC (\\server\...) path. File names may contain spaces, so a path runs until a quote,
    // a line break, the ":line N" of a stack frame, or the end of the text. Over-matching is safe here:
    // losing a few words of a message is better than leaking a name. The extension is kept to tell formats apart.
    [GeneratedRegex(@"(?:\b[A-Za-z]:\\|\\\\)[^\r\n'""`<>|]*?(?<ext>\.[A-Za-z0-9]{1,5})?(?=['""`<>|\r\n]|:line \d|$)")]
    private static partial Regex AbsolutePath();
}
