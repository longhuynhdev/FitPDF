using Windows.Foundation.Collections;
using Windows.Storage;

namespace ImageMerger.Services;

public enum AppTheme
{
    System,
    Light,
    Dark,
}

/// <summary>
/// Typed access to user preferences persisted in <c>LocalSettings</c>. Defaults are defined here only.
/// </summary>
public sealed class SettingsService
{
    private const string ThemeKey = "Theme";
    private const string LanguageKey = "Language";
    private const string LimitMbKey = "LimitMb";
    private const string SaveFoldersKey = "SaveFolders";
    private const string AskToSendCrashLogsKey = "AskToSendCrashLogs";
    private const string LastHandledCrashLogKey = "LastHandledCrashLog";

    private readonly IPropertySet _values = ApplicationData.Current.LocalSettings.Values;

    public AppTheme Theme
    {
        get => _values[ThemeKey] is int value && Enum.IsDefined((AppTheme)value) ? (AppTheme)value : AppTheme.System;
        set => _values[ThemeKey] = (int)value;
    }

    /// <summary>BCP-47 tag from <see cref="AppLanguage.Supported"/>.</summary>
    public string Language
    {
        get => _values[LanguageKey] is string value && AppLanguage.Supported.Contains(value) ? value : AppLanguage.Default;
        set => _values[LanguageKey] = value;
    }

    /// <summary>Size limit chosen last time, or null to use the app default.</summary>
    public double? LimitMb
    {
        get => _values[LimitMbKey] is double value && value > 0 ? value : null;
        set
        {
            if (value is double mb) _values[LimitMbKey] = mb;
            else _values.Remove(LimitMbKey);
        }
    }

    /// <summary>Recently used export folders, most recent first. May contain folders that no longer exist.</summary>
    // Newline-joined because LocalSettings has no string-array type and paths cannot contain '\n'.
    public IReadOnlyList<string> SaveFolders
    {
        get => _values[SaveFoldersKey] is string value
            ? value.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            : Array.Empty<string>();
        set => _values[SaveFoldersKey] = string.Join('\n', value);
    }

    public bool AskToSendCrashLogs
    {
        get => _values[AskToSendCrashLogsKey] is not bool value || value;
        set => _values[AskToSendCrashLogsKey] = value;
    }

    /// <summary>File name of the newest crash log the user sent or declined, or null if never asked.</summary>
    public string? LastHandledCrashLog
    {
        get => _values[LastHandledCrashLogKey] as string;
        set => _values[LastHandledCrashLogKey] = value;
    }
}
