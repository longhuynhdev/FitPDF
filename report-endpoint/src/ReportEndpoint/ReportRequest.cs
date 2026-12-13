using System.Text.Json.Serialization;

namespace ReportEndpoint;

/// <summary>Body the app POSTs to /v1/reports. Shared by crash reports and feedback.</summary>
public sealed class ReportRequest
{
    public const string KindCrash = "crash";
    public const string KindFeedback = "feedback";

    // Caps keep a single report readable in Telegram and bound what a stranger can push through the bot.
    public const int MaxAppVersionLength = 32;
    public const int MaxOsLength = 100;
    public const int MaxArchLength = 16;
    public const int MaxContactLength = 200;
    public const int MaxMessageLength = 3500; // feedback goes out as one sendMessage (4096-char limit)
    public const int MaxLogLength = 100_000;

    public string? Kind { get; set; }
    public string? AppVersion { get; set; }
    public string? Os { get; set; }
    public string? Arch { get; set; }
    public string? Message { get; set; }
    public string? Contact { get; set; }
    public string? Log { get; set; }

    /// <summary>Returns an error code for the response body, or null when the report is valid.</summary>
    public string? Validate()
    {
        if (Kind is not (KindCrash or KindFeedback)) return "invalid_kind";
        if (string.IsNullOrWhiteSpace(AppVersion) || AppVersion.Length > MaxAppVersionLength) return "invalid_app_version";
        if (Os?.Length > MaxOsLength) return "invalid_os";
        if (Arch?.Length > MaxArchLength) return "invalid_arch";
        if (Contact?.Length > MaxContactLength) return "invalid_contact";
        if (Message?.Length > MaxMessageLength) return "message_too_long";
        if (Log?.Length > MaxLogLength) return "log_too_long";

        if (Kind == KindFeedback && string.IsNullOrWhiteSpace(Message)) return "missing_message";
        if (Kind == KindCrash && string.IsNullOrWhiteSpace(Log)) return "missing_log";
        return null;
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ReportRequest))]
[JsonSerializable(typeof(ReportResponse))]
internal sealed partial class ReportJsonContext : JsonSerializerContext;

public sealed record ReportResponse(bool Ok, string? Error = null);
