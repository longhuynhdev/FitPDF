using Microsoft.UI.Xaml;

namespace ImageMerger.Helpers;

/// <summary>Static helpers for <c>x:Bind</c> function bindings.</summary>
public static class XamlFunctions
{
    public static Visibility ToVisibility(bool isVisible) =>
        isVisible ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility ToVisibilityInverse(bool isHidden) =>
        isHidden ? Visibility.Collapsed : Visibility.Visible;

    public static double DimIf(bool isDimmed) => isDimmed ? 0.55 : 1.0;
}
