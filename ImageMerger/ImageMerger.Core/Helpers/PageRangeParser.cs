using System.Text.RegularExpressions;

namespace ImageMerger.Helpers;

public enum PageRangeErrorKind
{
    /// <summary><see cref="PageRangeError.Part"/> is not a number or a range.</summary>
    InvalidPart,
    /// <summary>Range written backwards; <see cref="PageRangeError.First"/> &gt; <see cref="PageRangeError.Last"/>.</summary>
    Reversed,
    /// <summary>Only commas or spaces were typed.</summary>
    Empty,
    PageZero,
    /// <summary>A page above <see cref="PageRangeError.PageCount"/>.</summary>
    PageOutOfRange,
}

/// <summary>Why a page range is invalid; the app turns it into a message in the user's language.</summary>
public sealed record PageRangeError(PageRangeErrorKind Kind, string Part = "", int First = 0, int Last = 0, int PageCount = 0);

/// <summary>
/// Parses print-style page ranges (e.g. "1-3, 5") into 0-based indices, preserving input order and duplicates.
/// </summary>
public static partial class PageRangeParser
{
    // Use [0-9] instead of \d to match ASCII digits only; accept hyphen and en-dash.
    [GeneratedRegex(@"^([0-9]+)(?:\s*[-–]\s*([0-9]+))?$")]
    private static partial Regex PartRegex();

    /// <summary>
    /// Parses <paramref name="text"/> into 0-based page indices. Empty/whitespace yields <c>null</c> (all pages).
    /// </summary>
    public static bool TryParse(string text, int pageCount, out IReadOnlyList<int>? pageIndices, out PageRangeError? error)
    {
        pageIndices = null;
        error = null;
        if (string.IsNullOrWhiteSpace(text)) return true;

        var result = new List<int>();
        // Ignore empty entries so trailing commas while typing (e.g. "1, 2,") do not error.
        foreach (string part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            Match match = PartRegex().Match(part);
            if (!match.Success)
            {
                error = new PageRangeError(PageRangeErrorKind.InvalidPart, Part: part);
                return false;
            }

            if (!TryParsePage(match.Groups[1].Value, pageCount, out int first, out error)) return false;
            int last = first;
            if (match.Groups[2].Success && !TryParsePage(match.Groups[2].Value, pageCount, out last, out error)) return false;

            if (first > last)
            {
                error = new PageRangeError(PageRangeErrorKind.Reversed, Part: part, First: first, Last: last);
                return false;
            }

            for (int page = first; page <= last; page++) result.Add(page - 1);
        }

        if (result.Count == 0)
        {
            error = new PageRangeError(PageRangeErrorKind.Empty);
            return false;
        }

        pageIndices = result;
        return true;
    }

    /// <summary>
    /// Writes 0-based <paramref name="pageIndices"/> back as 1-based text that <see cref="TryParse"/> reads into the
    /// same list. Only ascending consecutive runs are merged, so order and duplicates survive.
    /// </summary>
    public static string Format(IReadOnlyList<int> pageIndices)
    {
        var parts = new List<string>();
        int i = 0;
        while (i < pageIndices.Count)
        {
            int start = i;
            while (i + 1 < pageIndices.Count && pageIndices[i + 1] == pageIndices[i] + 1) i++;

            int first = pageIndices[start] + 1;
            int last = pageIndices[i] + 1;
            parts.Add(first == last ? $"{first}" : $"{first}-{last}");
            i++;
        }
        return string.Join(", ", parts);
    }

    private static bool TryParsePage(string digits, int pageCount, out int page, out PageRangeError? error)
    {
        error = null;
        if (int.TryParse(digits, out page) && page >= 1 && page <= pageCount) return true;

        error = page == 0 && digits.Trim('0').Length == 0
            ? new PageRangeError(PageRangeErrorKind.PageZero)
            : new PageRangeError(PageRangeErrorKind.PageOutOfRange, PageCount: pageCount);
        return false;
    }
}
