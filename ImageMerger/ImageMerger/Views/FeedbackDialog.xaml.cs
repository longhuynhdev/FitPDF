using ImageMerger.Helpers;
using ImageMerger.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace ImageMerger.Views;

/// <summary>Feedback form. Send shows a thank-you note and closes shortly after; sending continues in the background.</summary>
public sealed partial class FeedbackDialog : ContentDialog
{
    private static readonly TimeSpan ThanksDuration = TimeSpan.FromSeconds(1.5);

    public FeedbackDialog(FeedbackViewModel viewModel)
    {
        ViewModel = viewModel;
        ViewModel.ResetForm();
        InitializeComponent();
    }

    public FeedbackViewModel ViewModel { get; }

    private async void OnSendClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        // Cancel the default close so the thank-you note is visible before the dialog goes.
        args.Cancel = true;
        ViewModel.Send();

        PrimaryButtonText = "";
        CloseButtonText = Localizer.Get("Feedback_Close");
        await Task.Delay(ThanksDuration);
        Hide();
    }
}
