using ImageMerger.Helpers;
using ImageMerger.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace ImageMerger.Views;

public sealed partial class ZoomDialog : ContentDialog
{
    // Room for the dialog's padding and border around the content.
    private const double ChromeHeight = 120;
    private const double ChromeWidth = 96;

    public ZoomDialog(ZoomViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();

        // XamlRoot is assigned after construction, so size the content once the dialog is shown.
        Opened += (_, _) =>
        {
            FitToWindow();
            XamlRoot.Changed += OnXamlRootChanged;
        };
        ViewModel.Emptied += Hide;
        Closed += (_, _) =>
        {
            XamlRoot.Changed -= OnXamlRootChanged;
            ViewModel.Dispose();
        };
    }

    public ZoomViewModel ViewModel { get; }

    private void OnXamlRootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => FitToWindow();

    private void FitToWindow()
    {
        ContentRoot.Width = Math.Max(320, XamlRoot.Size.Width * 0.9 - ChromeWidth);
        ContentRoot.Height = Math.Max(240, XamlRoot.Size.Height - ChromeHeight);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Hide();

    private void OnStartCropClick(object sender, RoutedEventArgs e)
    {
        CropFrame.Crop = ViewModel.CurrentCrop;
        ViewModel.StartCrop();
        // The frame becomes visible on the next layout pass; focus it then so arrow keys move it.
        DispatcherQueue.TryEnqueue(() => CropFrame.Focus(FocusState.Programmatic));
    }

    private void OnApplyCropClick(object sender, RoutedEventArgs e) => ViewModel.ApplyCrop(CropFrame.Crop);

    private void OnCancelCropClick(object sender, RoutedEventArgs e) => ViewModel.CancelCrop();

    // PreviewKeyDown: the dialog's inner ScrollViewer consumes arrow keys before KeyDown bubbles up.
    // While cropping, page commands are disabled, so arrows fall through to the crop frame.
    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            // Without a built-in close button, Escape is not guaranteed to dismiss the dialog.
            if (ViewModel.IsCropping) ViewModel.CancelCrop();
            else Hide();
            e.Handled = true;
            return;
        }

        RelayCommand? command = e.Key switch
        {
            VirtualKey.Left or VirtualKey.Up => ViewModel.PreviousCommand,
            VirtualKey.Right or VirtualKey.Down => ViewModel.NextCommand,
            VirtualKey.Delete => ViewModel.DeleteCommand,
            _ => null,
        };
        if (command is null || !command.CanExecute(null)) return;

        command.Execute(null);
        e.Handled = true;
    }
}
