using ImageMerger.Helpers;
using ImageMerger.Models;
using ImageMerger.Services.Diagnostics;

namespace ImageMerger.ViewModels;

/// <summary>
/// Background send plus the window's "not sent" notice, so a failed send can be retried after the dialog
/// has closed. One instance per window; the form itself belongs to each dialog, so no draft is shared.
/// Version details are added by <see cref="ReportClient"/>.
/// </summary>
public sealed partial class FeedbackViewModel : BindableBase
{
    private readonly ReportClient _reportClient;
    private bool _isFailureOpen;
    // shortcut: keeps only the latest failed feedback; a second failure before retrying replaces the first.
    private (FeedbackCategory Category, string Message, string Contact)? _failed;

    public FeedbackViewModel(ReportClient reportClient)
    {
        _reportClient = reportClient;
        RetryCommand = new AsyncRelayCommand(RetryAsync, () => _failed is not null);
    }

    public AsyncRelayCommand RetryCommand { get; }

    public int MaxMessageLength => ReportClient.MaxMessageLength;

    public int MaxContactLength => ReportClient.MaxContactLength;

    public bool IsFailureOpen
    {
        get => _isFailureOpen;
        private set => SetProperty(ref _isFailureOpen, value);
    }

    public static bool CanSend(string message) => !string.IsNullOrWhiteSpace(message);

    /// <summary>Returns at once and sends in the background; a failure opens the window's retry notice.</summary>
    public void Send(FeedbackCategory category, string message, string contact)
    {
        if (!CanSend(message)) return;

        _ = SendInBackgroundAsync((category, message.Trim(), contact.Trim()));
    }

    /// <summary>The notice closed, by the user or after a successful retry: the failed feedback is dropped.</summary>
    public void DiscardFailed()
    {
        _failed = null;
        RetryCommand.NotifyCanExecuteChanged();
        IsFailureOpen = false;
    }

    private async Task SendInBackgroundAsync((FeedbackCategory Category, string Message, string Contact) feedback)
    {
        if (await _reportClient.SendFeedbackAsync(feedback.Category, feedback.Message, feedback.Contact)) return;

        _failed = feedback;
        RetryCommand.NotifyCanExecuteChanged();
        IsFailureOpen = true;
    }

    private async Task RetryAsync()
    {
        // The notice stays open with its button disabled while retrying, so the user sees something happen.
        var feedback = _failed!.Value;
        if (!await _reportClient.SendFeedbackAsync(feedback.Category, feedback.Message, feedback.Contact)) return;

        DiscardFailed();
    }
}
