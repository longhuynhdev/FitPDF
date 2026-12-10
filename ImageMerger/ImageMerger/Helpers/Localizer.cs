using System.Globalization;
using Microsoft.Windows.ApplicationModel.Resources;

namespace ImageMerger.Helpers;

/// <summary>Looks up UI strings from <c>Strings/&lt;language&gt;/Resources.resw</c> for code-behind and ViewModels.</summary>
public static class Localizer
{
    private static readonly ResourceLoader Loader = new();

    public static string Get(string key)
    {
        // Show a missing key visibly instead of a blank label or a crash.
        try
        {
            string value = Loader.GetString(key);
            return value.Length > 0 ? value : $"[{key}]";
        }
        catch (Exception)
        {
            return $"[{key}]";
        }
    }

    public static string Format(string key, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, Get(key), args);

    /// <summary>
    /// Uses <c>{key}_One</c> when <paramref name="count"/> is 1, otherwise <c>{key}_Other</c>.
    /// English needs both forms; Vietnamese uses the same text for each.
    /// </summary>
    public static string Plural(string key, int count, params object?[] args) =>
        Format(count == 1 ? $"{key}_One" : $"{key}_Other", [count, .. args]);
}
