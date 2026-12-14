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

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    private readonly string _appVersion;
    private string? _cachedUrl;
    private DateTimeOffset _cachedAt;

    public ReportClient(string appVersion) => _appVersion = appVersion;

    public static string OsDescription => RuntimeInformation.OSDescription;

    public static string Architecture => RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();

    /// <summary>Returns true when the endpoint accepted the feedback. Failures are logged, never thrown.</summary>
    public async Task<bool> SendFeedbackAsync(
        FeedbackCategory category, string message, string? contact, CancellationToken cancellationToken = default)
    {
        // Fixed English tags, so reports read the same whatever language the app runs in.
        string tag = category switch
        {
            FeedbackCategory.Bug => "[Bug]",
            FeedbackCategory.Idea => "[Idea]",
            _ => "[Other]",
        };

        var body = new JsonObject
        {
            ["kind"] = "feedback",
            ["appVersion"] = _appVersion,
            ["os"] = OsDescription,
            ["arch"] = Architecture,
            ["message"] = $"{tag} {message}",
            ["contact"] = contact ?? "",
        };

        try
        {
            string url = await GetReportsUrlAsync(cancellationToken);
            using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            using HttpResponseMessage response = await Http.PostAsync(url, content, cancellationToken);
            if (response.IsSuccessStatusCode) return true;

            ErrorLog.Write(new HttpRequestException($"Feedback rejected: {(int)response.StatusCode}"), "Send feedback", isFatal: false);
            return false;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // Offline or timed out: the dialog keeps the text so the user can retry.
            ErrorLog.Write(ex, "Send feedback", isFatal: false);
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
