using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace ImageMerger.Services.PhoneReceive;

/// <summary>
/// Web server nhỏ chạy trong app để điện thoại (cùng Wi-Fi) gửi ảnh lên bằng Safari.
/// Dùng Kestrel, web server của ASP.NET Core: chạy được trong app desktop, không cần quyền admin
/// (khác với <c>HttpListener</c>, cần <c>netsh http add urlacl</c> khi lắng nghe trên IP LAN).
///
/// Vòng đời: <see cref="StartAsync"/> khi mở dialog lần đầu, sau đó chạy tới khi tắt app
/// hoặc người dùng bấm "Dừng nhận" (<see cref="StopAsync"/>).
/// Token và cổng được giữ nguyên suốt phiên app, nên trang đang mở trên điện thoại gửi thêm ảnh lúc nào cũng được,
/// kể cả sau khi dừng rồi bật lại. Tắt app thì link cũ hết hiệu lực.
/// </summary>
public sealed class PhoneReceiveServer
{
    /// <summary>Giới hạn mỗi file. Ảnh điện thoại thường vài MB; để rộng cho file PDF.</summary>
    private const long MaxFileBytes = 200_000_000;

    private static readonly Lazy<byte[]> UploadPage = new(LoadUploadPage);

    private readonly string _receiveFolder;
    private WebApplication? _app;

    /// <summary>Tạo một lần cho cả phiên app.</summary>
    private readonly string _token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16)); // 32 ký tự hex, không đoán được

    /// <summary>Cổng của lần chạy trước, 0 = chưa chạy lần nào (để hệ điều hành chọn).</summary>
    private int _port;

    /// <summary>IP và địa chỉ của lần chạy hiện tại. <c>null</c> khi server không chạy.</summary>
    private IPAddress? _ip;
    private Uri? _url;

    /// <param name="receiveFolder">Thư mục lưu file nhận được. Mỗi file nằm trong một thư mục con riêng.</param>
    public PhoneReceiveServer(string receiveFolder)
    {
        _receiveFolder = receiveFolder;
    }

    /// <summary>
    /// Báo khi nhận xong một file, kèm đường dẫn trên đĩa.
    /// Chạy trên luồng của Kestrel (không phải UI thread), nên bên nhận phải tự chuyển về UI thread.
    /// </summary>
    public event EventHandler<string>? FileReceived;

    /// <summary>
    /// Bật server trên IP mạng LAN của máy (nếu đang chạy đúng mạng thì dùng lại, không bật lại).
    /// Lần đầu để hệ điều hành chọn cổng, các lần sau dùng lại cổng đó.
    /// Trả về địa chỉ (có token) để đưa vào mã QR, hoặc <c>null</c> nếu máy không nối mạng nào.
    /// </summary>
    public async Task<Uri?> StartAsync(CancellationToken cancellationToken = default)
    {
        IPAddress? ip = LanAddress.Find();

        // Đang chạy và máy vẫn ở mạng cũ: giữ nguyên. Máy đã đổi mạng (IP khác) thì server cũ
        // không ai gọi tới được nữa, nên tắt và bật lại trên IP mới.
        if (_app is not null && ip is not null && ip.Equals(_ip)) return _url;

        await StopAsync();
        if (ip is null) return null;

        // Dùng lại cổng cũ để địa chỉ (mã QR) không đổi.
        WebApplication app = BuildApp(ip, _port);
        try
        {
            await app.StartAsync(cancellationToken);
        }
        catch (IOException) when (_port != 0)
        {
            // Cổng cũ đã bị chương trình khác chiếm (hiếm): đành lấy cổng mới, link trên điện thoại sẽ đổi.
            await app.DisposeAsync();
            app = BuildApp(ip, 0);
            await app.StartAsync(cancellationToken);
        }
        _app = app;

        // Sau khi Start, app.Urls chứa địa chỉ thật, với cổng mà hệ điều hành đã chọn.
        _port = new Uri(app.Urls.First()).Port;
        _ip = ip;
        _url = new UriBuilder(Uri.UriSchemeHttp, ip.ToString(), _port, "/") { Query = "t=" + _token }.Uri;
        return _url;
    }

    /// <param name="port">0 = để hệ điều hành chọn một cổng trống.</param>
    private WebApplication BuildApp(IPAddress ip, int port)
    {
        // CreateSlimBuilder: bản tối giản của WebApplication.CreateBuilder, ít tính năng hơn nhưng
        // hợp với trimming (app bật PublishTrimmed ở bản Release).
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

        // Truyền RequestDelegate (hàm nhận HttpContext) thay vì lambda có tham số tuỳ ý:
        // cách này không cần reflection để sinh code bind tham số, nên an toàn khi trim.
        app.MapGet("/", (RequestDelegate)ServePageAsync);
        app.MapPost("/upload", (RequestDelegate)ReceiveFileAsync);
        return app;
    }

    /// <summary>Tắt server. Gọi nhiều lần không sao.</summary>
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

    /// <summary>GET /?t=token: trả trang upload nhúng sẵn trong DLL.</summary>
    private async Task ServePageAsync(HttpContext context)
    {
        if (!HasValidToken(context))
        {
            await WriteExpiredAsync(context);
            return;
        }

        context.Response.ContentType = "text/html; charset=utf-8";
        context.Response.Headers.CacheControl = "no-store";
        await context.Response.Body.WriteAsync(UploadPage.Value, context.RequestAborted);
    }

    /// <summary>
    /// POST /upload?t=token&amp;name=IMG_0001.jpg: body là nội dung file (không dùng multipart).
    /// Chép thẳng từ request xuống đĩa theo stream, không đọc cả file vào RAM.
    /// </summary>
    private async Task ReceiveFileAsync(HttpContext context)
    {
        if (!HasValidToken(context))
        {
            await WriteExpiredAsync(context);
            return;
        }

        string fileName = FileNameSanitizer.Sanitize(context.Request.Query["name"]);

        // Từ chối ngay định dạng app không đọc được, để điện thoại báo lỗi thay vì "Đã gửi ✓"
        // mà file không vào danh sách. 415 = Unsupported Media Type.
        if (!SupportedFormats.IsSupportedInput(fileName))
        {
            context.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
            return;
        }

        // Mỗi file một thư mục con tên GUID: không bao giờ trùng tên, mà vẫn giữ được tên gốc để hiển thị.
        string folder = Path.Combine(_receiveFolder, Guid.NewGuid().ToString("N"));
        string path = Path.Combine(folder, fileName);
        Directory.CreateDirectory(folder);

        try
        {
            await using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                await context.Request.Body.CopyToAsync(file, context.RequestAborted);
            }
        }
        catch
        {
            // Upload hỏng giữa chừng (mất Wi-Fi, khoá màn hình, file quá lớn): xoá phần đã ghi.
            // Ném lại để Kestrel trả mã lỗi phù hợp (ví dụ 413 khi quá giới hạn).
            Directory.Delete(folder, recursive: true);
            throw;
        }

        // Chỉ báo khi file đã ghi xong, nên app không bao giờ đọc phải file dở dang.
        FileReceived?.Invoke(this, path);
        context.Response.StatusCode = StatusCodes.Status204NoContent;
    }

    private static Task WriteExpiredAsync(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.ContentType = "text/plain; charset=utf-8";
        return context.Response.WriteAsync("Liên kết đã hết hạn. Hãy quét lại mã QR trên máy tính.");
    }

    private static byte[] LoadUploadPage()
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("PhoneReceive.index.html")
            ?? throw new InvalidOperationException("Thiếu trang upload nhúng trong DLL.");
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }
}
