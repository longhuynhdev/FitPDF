using System.Runtime.InteropServices;
using ImageMerger.Services.Diagnostics;
using ImageMerger.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace ImageMerger.Views;

/// <summary>
/// QR dialog for phone uploads. Starts the server on open and auto-closes when the first file arrives;
/// closing the dialog leaves the server running.
/// </summary>
public sealed partial class PhoneReceiveDialog : ContentDialog
{
    public PhoneReceiveDialog(PhoneReceiveViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();

        // Unsubscribe on Closed so ViewModel does not retain closed dialog instances.
        Opened += async (_, _) =>
        {
            ViewModel.FileArrived += OnFileArrived;
            await ViewModel.StartAsync();
        };
        Closed += (_, _) => ViewModel.FileArrived -= OnFileArrived;
    }

    public PhoneReceiveViewModel ViewModel { get; }

    private void OnFileArrived(object? sender, EventArgs e) => Hide();

    private const string CopyGlyph = "";
    private const string CopiedGlyph = "";

    private int _copyClickCount;

    private async void OnCopyUrlClick(object sender, RoutedEventArgs e)
    {
        var package = new DataPackage();
        package.SetText(ViewModel.Url);
        try
        {
            Clipboard.SetContent(package);
        }
        catch (COMException ex)
        {
            // Another app can hold the clipboard open; without the "copied" tick the user simply clicks again.
            ErrorLog.Write(ex, "Copy phone URL", isFatal: false);
            return;
        }

        // Hide the URL with Opacity, not Collapsed, so the button keeps its height and the dialog does not jump.
        UrlText.Opacity = 0;
        CopiedText.Visibility = Visibility.Visible;
        CopyUrlIcon.Glyph = CopiedGlyph;
        CopyUrlIcon.Foreground = CopiedText.Foreground;

        // A newer click restarts the timer; only the latest one may restore the normal state.
        var click = ++_copyClickCount;
        await Task.Delay(TimeSpan.FromSeconds(2));
        if (click != _copyClickCount) return;

        UrlText.Opacity = 1;
        CopiedText.Visibility = Visibility.Collapsed;
        CopyUrlIcon.Glyph = CopyGlyph;
        CopyUrlIcon.ClearValue(IconElement.ForegroundProperty);
    }
}
