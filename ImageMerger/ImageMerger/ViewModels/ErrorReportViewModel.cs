using ImageMerger.Helpers;
using ImageMerger.Services.Diagnostics;

namespace ImageMerger.ViewModels;

/// <summary>
/// One error report the user reviews before sending: the exact log text plus an optional note.
/// One instance per dialog. Sending runs in the background, so the dialog can thank the user at once;
/// <paramref name="onSent"/> runs only once the endpoint has accepted the report.
/// </summary>
public sealed partial class ErrorReportViewModel(ReportClient reportClient, string log, Action? onSent = null) : BindableBase
{
    public string Log { get; } = log;

    public int MaxNoteLength => ReportClient.MaxNoteLength;

    /// <summary>The user chose Send. The result may still be pending, or may have failed.</summary>
    public bool IsSendRequested { get; private set; }

    public void Send(string note)
    {
        if (IsSendRequested) return;

        IsSendRequested = true;
        _ = SendInBackgroundAsync(note);
    }

    private async Task SendInBackgroundAsync(string note)
    {
        if (await reportClient.SendErrorLogAsync(Log, note)) onSent?.Invoke();
    }
}
