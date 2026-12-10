using System.Globalization;
using Microsoft.Windows.Globalization;

namespace ImageMerger.Services;

public static class AppLanguage
{
    public const string Vietnamese = "vi-VN";
    public const string English = "en-US";

    // Vietnamese even on English Windows: many target users run an English Windows install.
    public const string Default = Vietnamese;

    public static IReadOnlyList<string> Supported { get; } = (string[])[Vietnamese, English];

    /// <summary>Must run before any resource is loaded; already-created UI keeps its old strings.</summary>
    public static void Apply(string language)
    {
        ApplicationLanguages.PrimaryLanguageOverride = language;

        // Numbers and sizes follow the UI language ("1,5 MB" vs "1.5 MB").
        var culture = CultureInfo.GetCultureInfo(language);
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
    }

    /// <summary>Short code for the phone upload page.</summary>
    public static string ToPageLanguage(string language) => language == English ? "en" : "vi";
}
