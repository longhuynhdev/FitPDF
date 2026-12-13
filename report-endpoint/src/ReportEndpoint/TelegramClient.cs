using System.Net.Http.Headers;
using System.Text;

namespace ReportEndpoint;

/// <summary>Minimal Telegram Bot API client: plain-text messages and a text file with a caption.</summary>
public sealed class TelegramClient
{
    // Telegram caps: sendMessage text 4096 chars, document caption 1024 chars.
    private const int MaxTextLength = 4096;
    private const int MaxCaptionLength = 1024;

    private readonly HttpClient _http;
    private readonly Func<Task<string>> _getToken;
    private readonly string _chatId;

    public TelegramClient(HttpClient http, Func<Task<string>> getToken, string chatId)
    {
        _http = http;
        _getToken = getToken;
        _chatId = chatId;
    }

    public async Task SendMessageAsync(string text, CancellationToken ct)
    {
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["chat_id"] = _chatId,
            ["text"] = Truncate(text, MaxTextLength),
            ["disable_web_page_preview"] = "true",
        });
        await PostAsync("sendMessage", content, ct);
    }

    public async Task SendDocumentAsync(string caption, string fileName, string fileText, CancellationToken ct)
    {
        using var content = new MultipartFormDataContent
        {
            { new StringContent(_chatId), "chat_id" },
            { new StringContent(Truncate(caption, MaxCaptionLength)), "caption" },
        };
        var file = new ByteArrayContent(Encoding.UTF8.GetBytes(fileText));
        file.Headers.ContentType = new MediaTypeHeaderValue("text/plain") { CharSet = "utf-8" };
        content.Add(file, "document", fileName);
        await PostAsync("sendDocument", content, ct);
    }

    private async Task PostAsync(string method, HttpContent content, CancellationToken ct)
    {
        var token = await _getToken();
        using var response = await _http.PostAsync($"https://api.telegram.org/bot{token}/{method}", content, ct);
        if (!response.IsSuccessStatusCode)
        {
            // Telegram's error description never echoes the report text, so it is safe to surface in logs.
            var body = await response.Content.ReadAsStringAsync(ct);
            throw new TelegramException($"Telegram {method} failed: {(int)response.StatusCode} {Truncate(body, 300)}");
        }
    }

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : string.Concat(value.AsSpan(0, max - 1), "…");
}

public sealed class TelegramException(string message) : Exception(message);
