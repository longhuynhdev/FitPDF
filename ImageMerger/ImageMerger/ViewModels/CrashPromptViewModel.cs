using ImageMerger.Helpers;
using ImageMerger.Services;
using ImageMerger.Services.Diagnostics;

namespace ImageMerger.ViewModels;

/// <summary>
/// Startup notice offering to send crash logs left by earlier sessions. Sending or declining marks them
/// handled, so the notice returns only for newer crashes. A send that fails in the background leaves them
/// pending, so the next launch asks again.
/// </summary>
public sealed partial class CrashPromptViewModel : BindableBase
{
    private readonly SettingsService _settings;
    private readonly ReportClient _reportClient;
    private readonly IReadOnlyList<string> _pending;
    private bool _isOpen;

    public CrashPromptViewModel(SettingsService settings, ReportClient reportClient, string? logDirectory)
    {
        _settings = settings;
        _reportClient = reportClient;
        _pending = settings.AskToSendCrashLogs && logDirectory is not null
            ? ErrorLogFiles.FindCrashesAfter(logDirectory, settings.LastHandledCrashLog)
            : [];
        _isOpen = _pending.Count > 0;
        TurnOffCommand = new RelayCommand(TurnOff);
    }

    public bool IsOpen
    {
        get => _isOpen;
        private set => SetProperty(ref _isOpen, value);
    }

    public RelayCommand TurnOffCommand { get; }

    public ErrorReportViewModel CreateReport() =>
        new(_reportClient, ErrorLogFiles.ReadAll(_pending), MarkHandled);

    /// <summary>Called when the review dialog closes. A requested send is marked handled only once it succeeds.</summary>
    public void OnReportClosed(ErrorReportViewModel report)
    {
        if (report.IsSendRequested) IsOpen = false;
        else MarkHandled();
    }

    public void MarkHandled()
    {
        if (_pending.Count > 0) _settings.LastHandledCrashLog = Path.GetFileName(_pending[^1]);
        IsOpen = false;
    }

    private void TurnOff()
    {
        _settings.AskToSendCrashLogs = false;
        MarkHandled();
    }
}
