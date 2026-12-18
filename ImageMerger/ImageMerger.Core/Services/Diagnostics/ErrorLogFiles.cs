using System.Text;

namespace ImageMerger.Services.Diagnostics;

/// <summary>Reads error log files back for sending.</summary>
public static class ErrorLogFiles
{
    /// <summary>
    /// Crash files named after <paramref name="lastHandledName"/>, oldest first. Names sort by time, so the newest
    /// name the user has answered for works as a watermark. Empty when the folder is missing or unreadable.
    /// </summary>
    public static IReadOnlyList<string> FindCrashesAfter(string directory, string? lastHandledName)
    {
        try
        {
            if (!Directory.Exists(directory)) return [];

            return new DirectoryInfo(directory)
                .GetFiles($"{ErrorLog.CrashFilePrefix}*.txt")
                .Where(file => lastHandledName is null || string.CompareOrdinal(file.Name, lastHandledName) > 0)
                .OrderBy(file => file.Name, StringComparer.Ordinal)
                .Select(file => file.FullName)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Joins log files into one report; files that can no longer be read are skipped.</summary>
    public static string ReadAll(IReadOnlyList<string> paths)
    {
        var text = new StringBuilder();
        foreach (string path in paths)
        {
            string content;
            try
            {
                content = File.ReadAllText(path, Encoding.UTF8);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            if (text.Length > 0) text.AppendLine().AppendLine(new string('=', 60)).AppendLine();
            text.Append(content);
        }
        return text.ToString();
    }
}
