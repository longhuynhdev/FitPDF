using ImageMerger.Helpers;
using ImageMerger.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ImageMerger.Views;

/// <summary>Shows an error log before sending it. Send thanks the user at once; sending continues in the background.</summary>
public sealed partial class ErrorReportDialog : ContentDialog
{
    public ErrorReportDialog(ErrorReportViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public ErrorReportViewModel ViewModel { get; }

    private async void OnSendClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        // Cancel the default close so the thank-you note is visible before the dialog goes.
        args.Cancel = true;
        ViewModel.Send(NoteText.Text);

        Form.Visibility = Visibility.Collapsed;
        ThanksBar.IsOpen = true;
        PrimaryButtonText = "";
        CloseButtonText = Localizer.Get("ErrorReport_Close");
        await Task.Delay(FeedbackDialog.ThanksDuration);

        // The user may have closed it during the delay.
        if (IsLoaded) Hide();
    }
}
