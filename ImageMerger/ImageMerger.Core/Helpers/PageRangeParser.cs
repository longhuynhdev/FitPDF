using System.Text.RegularExpressions;

namespace ImageMerger.Helpers;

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
    public static bool TryParse(string text, int pageCount, out IReadOnlyList<int>? pageIndices, out string error)
    {
        pageIndices = null;
        error = "";
        if (string.IsNullOrWhiteSpace(text)) return true;

        var result = new List<int>();
        // Ignore empty entries so trailing commas while typing (e.g. "1, 2,") do not error.
        foreach (string part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            Match match = PartRegex().Match(part);
            if (!match.Success)
            {
                error = $"\"{part}\" không hợp lệ. Ví dụ: 1-3, 5";
                return false;
            }

            if (!TryParsePage(match.Groups[1].Value, pageCount, out int first, out error)) return false;
            int last = first;
            if (match.Groups[2].Success && !TryParsePage(match.Groups[2].Value, pageCount, out last, out error)) return false;

            if (first > last)
            {
                error = $"Số trang \"{part}\" bị ngược, hãy nhập {last}-{first}";
                return false;
            }

            for (int page = first; page <= last; page++) result.Add(page - 1);
        }

        if (result.Count == 0)
        {
            error = "Chưa nhập số trang hợp lệ. Ví dụ: 1-3, 5";
            return false;
        }

        pageIndices = result;
        return true;
    }

    private static bool TryParsePage(string digits, int pageCount, out int page, out string error)
    {
        error = "";
        if (int.TryParse(digits, out page) && page >= 1 && page <= pageCount) return true;

        error = page == 0 && digits.Trim('0').Length == 0
            ? "Số trang bắt đầu từ 1"
            : $"File chỉ có {pageCount} trang";
        return false;
    }
}
