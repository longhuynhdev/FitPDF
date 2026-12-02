using ImageMerger.Helpers;
using ImageMerger.Services.PhoneReceive;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;
using QRCoder;

namespace ImageMerger.ViewModels;

/// <summary>
/// ViewModel của dialog "Nhận từ điện thoại": bật/tắt server, tạo mã QR, đếm số file đã nhận.
/// </summary>
public sealed class PhoneReceiveViewModel : BindableBase
{
    private readonly PhoneReceiveServer _server;
    private readonly Action<string> _addFile;
    private readonly Action<bool> _receivingChanged;

    /// <summary>
    /// DispatcherQueue là hàng đợi việc của UI thread. Server báo file mới trên luồng nền,
    /// ta dùng <c>TryEnqueue</c> để đưa việc cập nhật danh sách về UI thread.
    /// </summary>
    private readonly DispatcherQueue _dispatcherQueue;

    private ImageSource? _qrCode;
    private string _url = "";
    private string _errorMessage = "";
    private int _receivedCount;
    private bool _isStarting;
    private bool _isRunning;
    private Task _startTask = Task.CompletedTask;

    /// <param name="server">Server nhận file, dùng lại cho mỗi lần mở dialog.</param>
    /// <param name="addFile">Thêm một file vào danh sách chính. Luôn được gọi trên UI thread.</param>
    /// <param name="receivingChanged">
    /// Báo <c>true</c> khi dialog mở (bắt đầu nhận), <c>false</c> khi đóng. MainViewModel dùng để tạm dừng ước tính dung lượng.
    /// </param>
    public PhoneReceiveViewModel(PhoneReceiveServer server, Action<string> addFile, Action<bool> receivingChanged)
    {
        _server = server;
        _addFile = addFile;
        _receivingChanged = receivingChanged;
        _dispatcherQueue = DispatcherQueue.GetForCurrentThread();
        _server.FileReceived += OnFileReceived;
    }

    /// <summary>Mã QR chứa địa chỉ trang upload. <c>null</c> khi server chưa chạy.</summary>
    public ImageSource? QrCode
    {
        get => _qrCode;
        private set => SetProperty(ref _qrCode, value);
    }

    /// <summary>Địa chỉ trang upload, hiện dưới mã QR để gõ tay khi không quét được.</summary>
    public string Url
    {
        get => _url;
        private set => SetProperty(ref _url, value);
    }

    /// <summary>Lỗi khi bật server. Rỗng nghĩa là không có lỗi.</summary>
    public string ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value)) OnPropertyChanged(nameof(HasError));
        }
    }

    public bool HasError => ErrorMessage.Length > 0;

    /// <summary>Đang bật server và tạo mã QR (hiện vòng xoay).</summary>
    public bool IsStarting
    {
        get => _isStarting;
        private set => SetProperty(ref _isStarting, value);
    }

    /// <summary>Server đang chạy và mã QR đã sẵn sàng.</summary>
    public bool IsRunning
    {
        get => _isRunning;
        private set => SetProperty(ref _isRunning, value);
    }

    public int ReceivedCount
    {
        get => _receivedCount;
        private set
        {
            if (SetProperty(ref _receivedCount, value)) OnPropertyChanged(nameof(ReceivedCountText));
        }
    }

    public string ReceivedCountText => ReceivedCount == 0
        ? "Đang chờ ảnh từ điện thoại…"
        : $"Đã nhận {ReceivedCount} ảnh";

    /// <summary>Bật server và tạo mã QR. Gọi khi dialog mở.</summary>
    public Task StartAsync() => _startTask = StartCoreAsync();

    private async Task StartCoreAsync()
    {
        ReceivedCount = 0;
        ErrorMessage = "";
        QrCode = null;
        Url = "";
        IsRunning = false;
        IsStarting = true;
        _receivingChanged(true);
        try
        {
            Uri? url = await _server.StartAsync();
            if (url is null)
            {
                ErrorMessage = "Máy tính chưa kết nối Wi-Fi hoặc mạng nội bộ. Hãy kết nối cùng mạng Wi-Fi với điện thoại rồi thử lại.";
                return;
            }

            Url = url.ToString();
            QrCode = await BitmapFactory.CreateAsync(CreateQrPng(Url));
            IsRunning = true;
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Không bật được chức năng nhận ảnh: {ex.Message}";
        }
        finally
        {
            IsStarting = false;
        }
    }

    /// <summary>
    /// Tắt server. Gọi khi dialog đóng. Link vẫn giữ nguyên trong phiên app,
    /// nên mở lại dialog thì trang cũ trên điện thoại bấm "Gửi lại" là được.
    /// </summary>
    public async Task StopAsync()
    {
        // Người dùng có thể đóng dialog khi server chưa bật xong: chờ bật xong rồi mới tắt,
        // nếu không server sẽ bật lên sau khi đã "tắt" và chạy mãi.
        await _startTask;
        IsRunning = false;
        await _server.StopAsync();
        _receivingChanged(false);
    }

    private void OnFileReceived(object? sender, string path)
    {
        _dispatcherQueue.TryEnqueue(() =>
        {
            ReceivedCount++;
            _addFile(path);
        });
    }

    /// <summary>QRCoder tạo ảnh PNG thuần .NET (không cần System.Drawing). ECC mức M: chịu được khoảng 15% hư hỏng.</summary>
    private static byte[] CreateQrPng(string text)
    {
        using var generator = new QRCodeGenerator();
        using QRCodeData data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        return new PngByteQRCode(data).GetGraphic(pixelsPerModule: 10);
    }
}
