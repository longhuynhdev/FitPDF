using ImageMerger.Helpers;
using ImageMerger.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace ImageMerger.Views;

/// <summary>Feedback form. Stays open while sending and on failure, so typed text is never lost.</summary>
public sealed partial class FeedbackDialog : ContentDialog
{
    public FeedbackDialog(FeedbackViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public FeedbackViewModel ViewModel { get; }

    private async void OnSendClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        // Keep the dialog open: success swaps the form for a thank-you note, failure shows the error.
        args.Cancel = true;
        if (!await ViewModel.SendAsync()) return;

        PrimaryButtonText = "";
        CloseButtonText = Localizer.Get("Feedback_Close");
    }
}
