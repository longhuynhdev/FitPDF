using ImageMerger.Helpers;
using ImageMerger.Models;
using ImageMerger.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ImageMerger.Views;

/// <summary>Feedback form. Send shows a thank-you note and closes shortly after; sending continues in the background.</summary>
public sealed partial class FeedbackDialog : ContentDialog
{
    // Shared with ErrorReportDialog so both thank-you notes stay up equally long.
    internal static readonly TimeSpan ThanksDuration = TimeSpan.FromSeconds(3);

    public FeedbackDialog(FeedbackViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public FeedbackViewModel ViewModel { get; }

    private void OnMessageChanged(object sender, TextChangedEventArgs e) =>
        IsPrimaryButtonEnabled = FeedbackViewModel.CanSend(MessageText.Text);

    private async void OnSendClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        // Cancel the default close so the thank-you note is visible before the dialog goes.
        args.Cancel = true;
        ViewModel.Send(SelectedCategory(), MessageText.Text, ContactText.Text);

        Form.Visibility = Visibility.Collapsed;
        ThanksBar.IsOpen = true;
        PrimaryButtonText = "";
        CloseButtonText = Localizer.Get("Feedback_Close");
        await Task.Delay(ThanksDuration);

        // The user may have closed it during the delay.
        if (IsLoaded) Hide();
    }

    private FeedbackCategory SelectedCategory() =>
        BugChoice.IsChecked == true ? FeedbackCategory.Bug
        : OtherChoice.IsChecked == true ? FeedbackCategory.Other
        : FeedbackCategory.Idea;
}
