using ImageMerger.Helpers;
using ImageMerger.Models;
using ImageMerger.Services.Diagnostics;

namespace ImageMerger.ViewModels;

/// <summary>Feedback form: message and optional contact. Version details are added by <see cref="ReportClient"/>.</summary>
public sealed partial class FeedbackViewModel : BindableBase
{
    private readonly ReportClient _reportClient;
    private string _message = "";
    private string _contact = "";
    private bool _isSending;
    private bool _isSent;
    private bool _hasError;
    private FeedbackCategory _category = FeedbackCategory.Idea;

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
        CategoryChoices[(int)_category].SetSelected(true);
    }

    public IReadOnlyList<ChoiceViewModel> CategoryChoices { get; }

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

    public bool IsSending
    {
        get => _isSending;
        private set
        {
            if (SetProperty(ref _isSending, value)) OnPropertiesChanged(nameof(CanSend), nameof(IsFormEnabled));
        }
    }

    public bool IsSent
    {
        get => _isSent;
        private set
        {
            if (SetProperty(ref _isSent, value)) OnPropertiesChanged(nameof(CanSend), nameof(IsFormVisible));
        }
    }

    public bool HasError
    {
        get => _hasError;
        private set => SetProperty(ref _hasError, value);
    }

    public bool CanSend => !IsSending && !IsSent && !string.IsNullOrWhiteSpace(Message);

    public bool IsFormEnabled => !IsSending;

    public bool IsFormVisible => !IsSent;

    private void OnCategoryChosen(ChoiceViewModel choice)
    {
        _category = (FeedbackCategory)choice.Index;
        foreach (ChoiceViewModel c in CategoryChoices) c.SetSelected(c == choice);
    }

    /// <summary>Returns true when sent. On failure the text stays so the user can retry.</summary>
    public async Task<bool> SendAsync()
    {
        if (!CanSend) return false;

        HasError = false;
        IsSending = true;
        bool sent = await _reportClient.SendFeedbackAsync(_category, Message.Trim(), Contact.Trim());
        IsSending = false;
        HasError = !sent;
        IsSent = sent;
        return sent;
    }
}
