using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace ImageMerger.Services.PhoneReceive;

/// <summary>
/// Embedded Kestrel LAN server for phone uploads (avoids HttpListener's admin URLACL requirement).
/// Keeps the same token and port across stop/restart within an app session so open phone tabs stay valid.
/// </summary>
public sealed class PhoneReceiveServer
{
    private const long MaxFileBytes = 200_000_000;

    // The page carries every language; the lang attribute picks one (vi is the default in the file).
    private const string DefaultPageLanguageTag = "<html lang=\"vi\">";
    private static readonly Lazy<string> UploadPage = new(LoadUploadPage);

    private readonly ReceivedFileStore _store;
    private WebApplication? _app;

    private readonly string _token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
    private int _port;
    private IPAddress? _ip;
    private Uri? _url;

    public PhoneReceiveServer(ReceivedFileStore store)
    {
        _store = store;
    }

    /// <summary>Raised on a Kestrel thread after a received file is fully written to disk.</summary>
    public event EventHandler<string>? FileReceived;

    /// <summary>
    /// Raised on a Kestrel thread when a phone loads the upload page with a valid token.
    /// Proves the phone can reach this PC through the firewall and Wi-Fi.
    /// </summary>
    public event EventHandler? PageServed;

    /// <summary>"vi" or "en": language of the upload page and of the expired-link message.</summary>
    public string PageLanguage { get; set; } = "vi";

    private bool IsEnglish => PageLanguage == "en";

    public async Task<Uri?> StartAsync(CancellationToken cancellationToken = default)
    {
        IPAddress? ip = LanAddress.Find();

        // Reuse running server if still on the same LAN IP; otherwise restart on the new IP.
        if (_app is not null && ip is not null && ip.Equals(_ip)) return _url;

        await StopAsync();
        if (ip is null) return null;

        WebApplication app = BuildApp(ip, _port);
        try
        {
            await app.StartAsync(cancellationToken);
        }
        catch (IOException) when (_port != 0)
        {
            // Previous port was taken; fall back to an OS-assigned port.
            await app.DisposeAsync();
            app = BuildApp(ip, 0);
            await app.StartAsync(cancellationToken);
        }
        _app = app;

        _port = new Uri(app.Urls.First()).Port;
        _ip = ip;
        _url = new UriBuilder(Uri.UriSchemeHttp, ip.ToString(), _port, "/") { Query = "t=" + _token }.Uri;
        return _url;
    }

    private WebApplication BuildApp(IPAddress ip, int port)
    {
        // CreateSlimBuilder and explicit RequestDelegate bindings are trim-safe for Release builds.
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory,
        });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.Listen(ip, port);
            options.Limits.MaxRequestBodySize = MaxFileBytes;
        });

        var app = builder.Build();
        app.MapGet("/", (RequestDelegate)ServePageAsync);
        app.MapPost("/upload", (RequestDelegate)ReceiveFileAsync);
        return app;
    }

    public async Task StopAsync()
    {
        if (_app is null) return;

        WebApplication app = _app;
        _app = null;
        _ip = null;
        _url = null;
        await app.StopAsync();
        await app.DisposeAsync();
    }

    private bool HasValidToken(HttpContext context) =>
        string.Equals(context.Request.Query["t"], _token, StringComparison.Ordinal);

    private async Task ServePageAsync(HttpContext context)
    {
        if (!HasValidToken(context))
        {
            await WriteExpiredAsync(context);
            return;
        }

        PageServed?.Invoke(this, EventArgs.Empty);
        context.Response.ContentType = "text/html; charset=utf-8";
        context.Response.Headers.CacheControl = "no-store";
        string page = UploadPage.Value.Replace(DefaultPageLanguageTag, $"<html lang=\"{PageLanguage}\">", StringComparison.Ordinal);
        await context.Response.WriteAsync(page, context.RequestAborted);
    }

    // Streams raw file body directly to disk (no multipart buffering).
    private async Task ReceiveFileAsync(HttpContext context)
    {
        if (!HasValidToken(context))
        {
            await WriteExpiredAsync(context);
            return;
        }

        string fileName = FileNameSanitizer.Sanitize(context.Request.Query["name"]);

        if (!SupportedFormats.IsSupportedInput(fileName))
        {
            context.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
            return;
        }

        string path = _store.CreatePath(fileName);

        try
        {
            await using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                await context.Request.Body.CopyToAsync(file, context.RequestAborted);
            }
        }
        catch
        {
            // Clean up partial file and rethrow so Kestrel returns the appropriate status (e.g. 413).
            _store.TryDelete(path);
            throw;
        }

        FileReceived?.Invoke(this, path);
        context.Response.StatusCode = StatusCodes.Status204NoContent;
    }

    private Task WriteExpiredAsync(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.ContentType = "text/plain; charset=utf-8";
        return context.Response.WriteAsync(IsEnglish
            ? "This link has expired. Scan the QR code on the computer again."
            : "Đường link đã hết hạn. Hãy quét lại mã QR trên máy tính.");
    }

    private static string LoadUploadPage()
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("PhoneReceive.index.html")
            ?? throw new InvalidOperationException("The embedded upload page is missing.");
        using var reader = new StreamReader(stream);
        string page = reader.ReadToEnd();
        if (!page.Contains(DefaultPageLanguageTag, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The upload page must start with " + DefaultPageLanguageTag);
        }
        return page;
    }
}
