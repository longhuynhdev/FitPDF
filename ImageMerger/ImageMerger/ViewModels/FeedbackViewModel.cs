using ImageMerger.Helpers;
using ImageMerger.Models;
using ImageMerger.Services.Diagnostics;

namespace ImageMerger.ViewModels;

/// <summary>
/// Feedback form plus its background send. One instance per window, so a failed send can be retried
/// from the window after the dialog has closed. Version details are added by <see cref="ReportClient"/>.
/// </summary>
public sealed partial class FeedbackViewModel : BindableBase
{
    private readonly ReportClient _reportClient;
    private string _message = "";
    private string _contact = "";
    private bool _isSent;
    private bool _isFailureOpen;
    private FeedbackCategory _category;
    // shortcut: keeps only the latest failed feedback; a second failure before retrying replaces the first.
    private (FeedbackCategory Category, string Message, string Contact)? _failed;

    public FeedbackViewModel(ReportClient reportClient)
    {
        _reportClient = reportClient;

        // Order matches FeedbackCategory enum values.
        CategoryChoices = (ChoiceViewModel[])
        [
            new ChoiceViewModel((int)FeedbackCategory.Idea, Localizer.Get("Feedback_CategoryIdea"), OnCategoryChosen),
            new ChoiceViewModel((int)FeedbackCategory.Bug, Localizer.Get("Feedback_CategoryBug"), OnCategoryChosen),
            new ChoiceViewModel((int)FeedbackCategory.Other, Localizer.Get("Feedback_CategoryOther"), OnCategoryChosen),
        ];
        RetryCommand = new AsyncRelayCommand(RetryAsync, () => _failed is not null);
        ResetForm();
    }

    public IReadOnlyList<ChoiceViewModel> CategoryChoices { get; }

    public AsyncRelayCommand RetryCommand { get; }

    public int MaxMessageLength => ReportClient.MaxMessageLength;

    public int MaxContactLength => ReportClient.MaxContactLength;

    public string Message
    {
        get => _message;
        set
        {
            if (SetProperty(ref _message, value)) OnPropertyChanged(nameof(CanSend));
        }
    }

    public string Contact
    {
        get => _contact;
        set => SetProperty(ref _contact, value);
    }

    public bool IsSent
    {
        get => _isSent;
        private set
        {
            if (SetProperty(ref _isSent, value)) OnPropertiesChanged(nameof(CanSend), nameof(IsFormVisible));
        }
    }

    public bool CanSend => !IsSent && !string.IsNullOrWhiteSpace(Message);

    public bool IsFormVisible => !IsSent;

    /// <summary>The window's "not sent" notice. Closing it discards the failed feedback.</summary>
    public bool IsFailureOpen
    {
        get => _isFailureOpen;
        set
        {
            if (!SetProperty(ref _isFailureOpen, value) || value) return;
            _failed = null;
            RetryCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>Clears the form for a new dialog; a failed send waiting for retry is kept.</summary>
    public void ResetForm()
    {
        Message = "";
        Contact = "";
        IsSent = false;
        OnCategoryChosen(CategoryChoices[(int)FeedbackCategory.Idea]);
    }

    /// <summary>Thanks the user at once and sends in the background; a failure opens the window's retry notice.</summary>
    public void Send()
    {
        if (!CanSend) return;

        IsSent = true;
        _ = SendInBackgroundAsync((_category, Message.Trim(), Contact.Trim()));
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

        IsFailureOpen = false;
    }

    private void OnCategoryChosen(ChoiceViewModel choice)
    {
        _category = (FeedbackCategory)choice.Index;
        foreach (ChoiceViewModel c in CategoryChoices) c.SetSelected(c == choice);
    }
}
