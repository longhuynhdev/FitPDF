using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace ImageMerger.Services.Diagnostics;

/// <summary>
/// Writes one sanitized text file per error. Fatal errors (<c>crash-*.txt</c>) are kept apart from errors
/// the app recovered from (<c>error-*.txt</c>), so frequent recoverable errors never push out crash reports.
/// </summary>
public static class ErrorLog
{
    public const string CrashFilePrefix = "crash-";
    public const string ErrorFilePrefix = "error-";
    private const int MaxFilesPerKind = 5;

    private static readonly Lock Gate = new();
    private static string? _directory;
    private static string _appVersion = "";
    private static Exception? _lastWritten;

    public static string? LogDirectory => _directory;

    public static void Initialize(string directory, string appVersion)
    {
        _directory = directory;
        _appVersion = appVersion;
    }

    /// <summary>
    /// Synchronous on purpose: a crashing process may end before any awaited write completes. Never throws.
    /// Returns the file written, or null when nothing was written.
    /// </summary>
    public static string? Write(Exception exception, string source, bool isFatal)
    {
        if (_directory is null) return null;

        lock (Gate)
        {
            // A crash can be reported by more than one handler; keep a single file for it.
            if (ReferenceEquals(exception, _lastWritten)) return null;
            _lastWritten = exception;

            try
            {
                Directory.CreateDirectory(_directory);
                string prefix = isFatal ? CrashFilePrefix : ErrorFilePrefix;
                DateTimeOffset now = DateTimeOffset.Now;
                string fileName = $"{prefix}{now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture)}.txt";
                string text = ErrorReportSanitizer.Sanitize(
                    Format(exception, source, isFatal, now), Environment.UserName, Environment.MachineName);
                string path = Path.Combine(_directory, fileName);
                File.WriteAllText(path, text, Encoding.UTF8);
                DeleteOldFiles(prefix);
                return path;
            }
            catch (Exception)
            {
                // Logging must never cause a second failure, least of all inside a crash handler.
                return null;
            }
        }
    }

    private static string Format(Exception exception, string source, bool isFatal, DateTimeOffset time)
    {
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"Time: {time:yyyy-MM-dd HH:mm:ss zzz}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Kind: {(isFatal ? "crash" : "recovered error")}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Source: {source}");
        text.AppendLine(CultureInfo.InvariantCulture, $"App: {_appVersion}");
        text.AppendLine(CultureInfo.InvariantCulture, $"OS: {RuntimeInformation.OSDescription}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Architecture: {RuntimeInformation.ProcessArchitecture}");
        text.AppendLine(CultureInfo.InvariantCulture, $"HResult: 0x{exception.HResult:X8}");
        text.AppendLine();
        // ToString() includes the type, message, inner exceptions and stack traces.
        text.AppendLine(exception.ToString());
        return text.ToString();
    }

    private static void DeleteOldFiles(string prefix)
    {
        IEnumerable<FileInfo> old = new DirectoryInfo(_directory!)
            .GetFiles($"{prefix}*.txt")
            .OrderByDescending(file => file.Name, StringComparer.Ordinal)
            .Skip(MaxFilesPerKind);
        foreach (FileInfo file in old) file.Delete();
    }
}
