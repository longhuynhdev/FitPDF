using ImageMerger.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ImageMerger.Views;

public sealed partial class PreviewDialog : ContentDialog
{
    public PreviewDialog(PreviewViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();

        // The ViewModel subscribes to ExportViewModel; release it so closed dialogs are not retained.
        Closed += (_, _) => ViewModel.Dispose();
    }

    public PreviewViewModel ViewModel { get; }

    // ItemsRepeater only realizes pages near the viewport, so pages render on demand.
    private void OnPageElementPrepared(ItemsRepeater sender, ItemsRepeaterElementPreparedEventArgs args)
    {
        if (sender.ItemsSourceView.GetAt(args.Index) is PreviewPageViewModel page) ViewModel.RequestThumbnail(page);
    }

    private void OnPageElementClearing(ItemsRepeater sender, ItemsRepeaterElementClearingEventArgs args)
    {
        if (args.Element is FrameworkElement { DataContext: PreviewPageViewModel page }) ViewModel.ReleaseThumbnailRequest(page);
    }
}
