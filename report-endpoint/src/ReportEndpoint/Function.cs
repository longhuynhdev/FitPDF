using System.Text;
using System.Text.Json;
using Amazon.Lambda.APIGatewayEvents;
using Amazon.Lambda.Core;
using Amazon.SimpleSystemsManagement;
using Amazon.SimpleSystemsManagement.Model;

[assembly: LambdaSerializer(typeof(Amazon.Lambda.Serialization.SystemTextJson.DefaultLambdaJsonSerializer))]

namespace ReportEndpoint;

/// <summary>
/// Receives crash reports and feedback from Minh Chung Oi over a Lambda Function URL and forwards them to Telegram.
/// Privacy: the body is never logged and the caller's IP is never read or stored.
/// </summary>
public sealed class Function
{
    public const string ReportsPath = "/v1/reports";
    // Field caps do the real limiting; this only rejects junk early. Default System.Text.Json escapes
    // non-ASCII as \uXXXX (6 bytes per char), so a valid 100k-char Vietnamese log can approach 600 KB.
    public const int MaxBodyBytes = 1024 * 1024;

    // Static so warm invocations reuse the connection pool and the decrypted token.
    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromSeconds(10) };
    private static Task<string>? _botTokenTask;

    private readonly TelegramClient _telegram;

    public Function()
        : this(new TelegramClient(SharedHttp, GetBotTokenAsync, RequiredEnv("TELEGRAM_CHAT_ID")))
    {
    }

    public Function(TelegramClient telegram) => _telegram = telegram;

    public async Task<APIGatewayHttpApiV2ProxyResponse> FunctionHandler(
        APIGatewayHttpApiV2ProxyRequest request, ILambdaContext context)
    {
        var http = request.RequestContext?.Http;
        if (http?.Path != ReportsPath) return Respond(404, "not_found");
        if (http.Method != "POST") return Respond(405, "method_not_allowed");

        var body = DecodeBody(request);
        if (body is null) return Respond(400, "missing_body");
        if (Encoding.UTF8.GetByteCount(body) > MaxBodyBytes) return Respond(413, "body_too_large");

        ReportRequest? report;
        try
        {
            report = JsonSerializer.Deserialize(body, ReportJsonContext.Default.ReportRequest);
        }
        catch (JsonException)
        {
            return Respond(400, "invalid_json");
        }
        if (report is null) return Respond(400, "invalid_json");

        var error = report.Validate();
        if (error is not null) return Respond(400, error);

        // Leave a margin under the Lambda timeout so we can still answer 502 instead of timing out.
        using var cts = new CancellationTokenSource(context.RemainingTime - TimeSpan.FromSeconds(2));
        try
        {
            await ForwardAsync(report, cts.Token);
        }
        catch (Exception ex)
        {
            // Exception messages here come from SSM, HttpClient or Telegram and never contain the report text.
            context.Logger.LogError($"Forwarding {report.Kind} failed: {ex.GetType().Name}: {ex.Message}");
            // 502 tells the app to keep the log and offer to send it again later.
            return Respond(502, "forward_failed");
        }

        return Respond(200);
    }

    private Task ForwardAsync(ReportRequest report, CancellationToken ct)
    {
        var header = BuildHeader(report);
        if (report.Kind == ReportRequest.KindFeedback)
            return _telegram.SendMessageAsync($"{header}\n\n{report.Message}", ct);

        var caption = string.IsNullOrWhiteSpace(report.Message) ? header : $"{header}\n\n{report.Message}";
        var fileName = $"crash-{DateTime.UtcNow:yyyyMMdd-HHmmss}.txt";
        return _telegram.SendDocumentAsync(caption, fileName, report.Log!, ct);
    }

    internal static string BuildHeader(ReportRequest report)
    {
        var title = report.Kind == ReportRequest.KindCrash ? "🐞 Crash report" : "💬 Feedback";
        var platform = string.Join(" · ", new[] { $"Minh Chung Oi {report.AppVersion}", report.Os, report.Arch }
            .Where(s => !string.IsNullOrWhiteSpace(s)));
        var sb = new StringBuilder().Append(title).Append('\n').Append(platform);
        if (!string.IsNullOrWhiteSpace(report.Contact)) sb.Append("\nContact: ").Append(report.Contact);
        return sb.ToString();
    }

    private static string? DecodeBody(APIGatewayHttpApiV2ProxyRequest request)
    {
        if (string.IsNullOrEmpty(request.Body)) return null;
        if (!request.IsBase64Encoded) return request.Body;
        try
        {
            return Encoding.UTF8.GetString(Convert.FromBase64String(request.Body));
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static APIGatewayHttpApiV2ProxyResponse Respond(int status, string? error = null) => new()
    {
        StatusCode = status,
        Headers = new Dictionary<string, string> { ["Content-Type"] = "application/json" },
        Body = JsonSerializer.Serialize(new ReportResponse(error is null, error), ReportJsonContext.Default.ReportResponse),
    };

    private static async Task<string> GetBotTokenAsync()
    {
        // Cache across warm invocations, but drop a failed load so the next request retries SSM.
        var task = _botTokenTask ??= LoadBotTokenAsync();
        try
        {
            return await task;
        }
        catch
        {
            _botTokenTask = null;
            throw;
        }
    }

    private static async Task<string> LoadBotTokenAsync()
    {
        using var ssm = new AmazonSimpleSystemsManagementClient();
        var result = await ssm.GetParameterAsync(new GetParameterRequest
        {
            Name = RequiredEnv("TELEGRAM_TOKEN_PARAM"),
            WithDecryption = true,
        });
        return result.Parameter.Value;
    }

    private static string RequiredEnv(string name) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"Environment variable {name} is not set.");
}
