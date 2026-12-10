using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace ImageMerger.Helpers;

/// <summary>
/// Left/Right arrows move focus between the controls inside the element it is set on (a chip group, a button pair).
/// </summary>
/// <remarks>
/// XYFocusKeyboardNavigation alone did not move focus here. Handled in PreviewKeyDown so it runs before
/// the focused control and any ancestor ScrollViewer can consume the key. Focus stays put at either end.
/// </remarks>
public static class ArrowKeyFocus
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(ArrowKeyFocus), new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(UIElement element) => (bool)element.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(UIElement element, bool value) => element.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement element) return;

        element.PreviewKeyDown -= OnPreviewKeyDown;
        if ((bool)e.NewValue) element.PreviewKeyDown += OnPreviewKeyDown;
    }

    private static void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        FocusNavigationDirection direction;
        switch (e.Key)
        {
            case VirtualKey.Left: direction = FocusNavigationDirection.Left; break;
            case VirtualKey.Right: direction = FocusNavigationDirection.Right; break;
            default: return;
        }

        // SearchRoot keeps focus inside this group; it is also required when the app has a XamlRoot.
        FocusManager.TryMoveFocus(direction, new FindNextElementOptions { SearchRoot = (DependencyObject)sender });
        e.Handled = true;
    }
}
