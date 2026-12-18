using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using ImageMerger.Models;

namespace ImageMerger.Services.Diagnostics;

/// <summary>Sends crash reports and feedback to the report endpoint (<c>POST /v1/reports</c>).</summary>
public sealed class ReportClient
{
    // The Lambda URL changes when the stack is recreated, so it is looked up in api.json; this is the only fixed address.
    private const string ApiConfigUrl = "https://getfitpdf.pages.dev/api.json";
    private const string FallbackReportsUrl = "https://ug7mxkkbi5o5dsk2pahzmfqeri0ppome.lambda-url.ap-southeast-1.on.aws/v1/reports";
    private static readonly TimeSpan ConfigTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ConfigCacheDuration = TimeSpan.FromMinutes(5);

    // The endpoint caps the message at 3500 characters; leave room for the category tag.
    public const int MaxMessageLength = 3480;
    public const int MaxContactLength = 200;
    public const int MaxNoteLength = 1000;
    private const int MaxLogLength = 100_000;

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    private readonly string _appVersion;
    private string? _cachedUrl;
    private DateTimeOffset _cachedAt;

    public ReportClient(string appVersion) => _appVersion = appVersion;

    public static string OsDescription => RuntimeInformation.OSDescription;

    public static string Architecture => RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();

    /// <summary>Returns true when the endpoint accepted the feedback. Failures are never thrown.</summary>
    public Task<bool> SendFeedbackAsync(
        FeedbackCategory category, string message, string? contact, CancellationToken cancellationToken = default)
    {
        // Fixed English tags, so reports read the same whatever language the app runs in.
        string tag = category switch
        {
            FeedbackCategory.Bug => "[Bug]",
            FeedbackCategory.Idea => "[Idea]",
            _ => "[Other]",
        };

        var body = CreateBody("feedback");
        body["message"] = $"{tag} {message}";
        body["contact"] = contact ?? "";
        return PostAsync(body, cancellationToken);
    }

    /// <summary>
    /// Sends error log text the user has reviewed, with an optional note. The endpoint only knows "crash";
    /// the log itself tells a crash from a recovered error. Failures are never thrown.
    /// </summary>
    public Task<bool> SendErrorLogAsync(string log, string? note, CancellationToken cancellationToken = default)
    {
        // Keep the newest part: combined logs are oldest first.
        if (log.Length > MaxLogLength) log = log[^MaxLogLength..];

        var body = CreateBody("crash");
        body["log"] = log;
        if (!string.IsNullOrWhiteSpace(note)) body["message"] = note.Trim();
        return PostAsync(body, cancellationToken);
    }

    private JsonObject CreateBody(string kind) => new()
    {
        ["kind"] = kind,
        ["appVersion"] = _appVersion,
        ["os"] = OsDescription,
        ["arch"] = Architecture,
    };

    // Not written to ErrorLog: offline or a busy endpoint is normal on users' machines and would only
    // push real errors out of the capped log folder.
    private async Task<bool> PostAsync(JsonObject body, CancellationToken cancellationToken)
    {
        try
        {
            string url = await GetReportsUrlAsync(cancellationToken);
            using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            using HttpResponseMessage response = await Http.PostAsync(url, content, cancellationToken);
            if (response.IsSuccessStatusCode) return true;

            Debug.WriteLine($"[Report] Rejected: {(int)response.StatusCode}");
            return false;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Debug.WriteLine($"[Report] Failed: {ex.Message}");
            return false;
        }
    }

    private async Task<string> GetReportsUrlAsync(CancellationToken cancellationToken)
    {
        if (_cachedUrl is not null && DateTimeOffset.UtcNow - _cachedAt < ConfigCacheDuration) return _cachedUrl;

        string url = FallbackReportsUrl;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(ConfigTimeout);
            string json = await Http.GetStringAsync(ApiConfigUrl, timeout.Token);
            string? configured = JsonNode.Parse(json)?["reportsUrl"]?.GetValue<string>();
            // User text is posted here, so only accept an absolute https address.
            if (Uri.TryCreate(configured, UriKind.Absolute, out Uri? uri) && uri.Scheme == Uri.UriSchemeHttps) url = configured!;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException)
        {
            if (cancellationToken.IsCancellationRequested) throw;
        }

        _cachedUrl = url;
        _cachedAt = DateTimeOffset.UtcNow;
        return url;
    }
}
