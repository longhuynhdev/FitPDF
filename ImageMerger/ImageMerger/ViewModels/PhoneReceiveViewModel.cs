using System.Diagnostics;
using ImageMerger.Helpers;
using ImageMerger.Services;
using ImageMerger.Services.PhoneReceive;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;
using QRCoder;

namespace ImageMerger.ViewModels;

/// <summary>
/// Nhận ảnh từ điện thoại: bật server, tạo mã QR, chuyển file nhận được vào danh sách chính.
/// Server bật khi mở dialog lần đầu và chạy tới khi tắt app hoặc khi người dùng bấm "Dừng nhận",
/// để người dùng gửi thêm ảnh lúc nào cũng được mà không phải mở lại dialog.
/// </summary>
public sealed class PhoneReceiveViewModel : BindableBase
{
    /// <summary>Không có ảnh mới trong khoảng này thì coi như hết một đợt gửi.</summary>
    private static readonly TimeSpan BatchQuietPeriod = TimeSpan.FromSeconds(3);

    private readonly PhoneReceiveServer _server;
    private readonly Action<string> _addFile;
    private readonly Action<bool> _batchActiveChanged;

    /// <summary>
    /// DispatcherQueue là hàng đợi việc của UI thread. Server báo file mới trên luồng nền,
    /// ta dùng <c>TryEnqueue</c> để đưa việc cập nhật danh sách về UI thread.
    /// </summary>
    private readonly DispatcherQueue _dispatcherQueue;

    /// <summary>
    /// DispatcherQueueTimer: bộ hẹn giờ chạy Tick trên UI thread. Mỗi ảnh tới thì đặt lại từ đầu;
    /// chỉ khi đủ <see cref="BatchQuietPeriod"/> không có ảnh mới thì Tick mới chạy (kết thúc đợt).
    /// </summary>
    private readonly DispatcherQueueTimer _batchTimer;
    private bool _isBatchActive;

    private ImageSource? _qrCode;
    private string _url = "";
    private string _networkName = "";
    private string _errorMessage = "";
    private bool _isStarting;
    private bool _isRunning;
    private Task _startTask = Task.CompletedTask;

    /// <param name="server">Server nhận file.</param>
    /// <param name="addFile">Thêm một file vào danh sách chính. Luôn được gọi trên UI thread.</param>
    /// <param name="batchActiveChanged">
    /// Báo <c>true</c> khi bắt đầu một đợt ảnh tới, <c>false</c> khi đã yên <see cref="BatchQuietPeriod"/>.
    /// MainViewModel dùng để chỉ ước tính dung lượng một lần sau mỗi đợt.
    /// </param>
    public PhoneReceiveViewModel(PhoneReceiveServer server, Action<string> addFile, Action<bool> batchActiveChanged)
    {
        _server = server;
        _addFile = addFile;
        _batchActiveChanged = batchActiveChanged;
        _dispatcherQueue = DispatcherQueue.GetForCurrentThread();

        _batchTimer = _dispatcherQueue.CreateTimer();
        _batchTimer.Interval = BatchQuietPeriod;
        _batchTimer.IsRepeating = false;
        _batchTimer.Tick += (_, _) => EndBatch();

        _server.FileReceived += OnFileReceived;
        StopCommand = new AsyncRelayCommand(StopAsync, () => IsRunning);
    }

    /// <summary>
    /// Báo mỗi khi nhận xong một file (trên UI thread, sau khi đã thêm vào danh sách).
    /// Dialog dùng để tự đóng khi ảnh đầu tiên tới.
    /// </summary>
    public event EventHandler? FileArrived;

    /// <summary>Nút "Dừng nhận": tắt server. Mở lại dialog thì bật lại, link trên điện thoại vẫn như cũ.</summary>
    public AsyncRelayCommand StopCommand { get; }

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

    /// <summary>Tên mạng (Wi-Fi) máy tính đang dùng. Rỗng nếu không đọc được.</summary>
    public string NetworkName
    {
        get => _networkName;
        private set
        {
            if (SetProperty(ref _networkName, value)) OnPropertyChanged(nameof(HasNetworkName));
        }
    }

    public bool HasNetworkName => NetworkName.Length > 0;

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

    /// <summary>Server đang chạy. Thanh công cụ hiện chỉ báo "Đang nhận" khi true.</summary>
    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            if (SetProperty(ref _isRunning, value)) StopCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>
    /// Gọi khi dialog mở: bật server nếu chưa chạy (đang chạy đúng mạng thì dùng lại) và tạo mã QR.
    /// </summary>
    public Task StartAsync() => _startTask = StartCoreAsync();

    private async Task StartCoreAsync()
    {
        ErrorMessage = "";
        QrCode = null;
        Url = "";
        NetworkName = "";
        IsStarting = true;
        try
        {
            Uri? url = await _server.StartAsync();
            if (url is null)
            {
                IsRunning = false;
                ErrorMessage = "Máy tính chưa kết nối Wi-Fi hoặc mạng nội bộ. Hãy kết nối cùng mạng Wi-Fi với điện thoại rồi thử lại.";
                return;
            }

            IsRunning = true;
            Url = url.ToString();
            QrCode = await BitmapFactory.CreateAsync(CreateQrPng(Url));
            NetworkName = await TryGetNetworkNameAsync(url.Host);
        }
        catch (Exception ex)
        {
            IsRunning = false;
            ErrorMessage = $"Không bật được chức năng nhận ảnh: {ex.Message}";
        }
        finally
        {
            IsStarting = false;
        }
    }

    private async Task StopAsync()
    {
        // Có thể đang bật dở (vừa mở dialog): chờ bật xong rồi mới tắt,
        // nếu không server sẽ bật lên sau khi đã "tắt" và chạy mãi.
        await _startTask;
        await _server.StopAsync();
        IsRunning = false;
        EndBatch();
    }

    private void OnFileReceived(object? sender, string path)
    {
        _dispatcherQueue.TryEnqueue(() =>
        {
            // Báo bắt đầu đợt TRƯỚC khi thêm file, để lần ước tính mà AddFiles yêu cầu được hoãn lại.
            if (!_isBatchActive)
            {
                _isBatchActive = true;
                _batchActiveChanged(true);
            }
            _batchTimer.Stop();
            _batchTimer.Start();

            _addFile(path);
            FileArrived?.Invoke(this, EventArgs.Empty);
        });
    }

    private void EndBatch()
    {
        _batchTimer.Stop();
        if (!_isBatchActive) return;

        _isBatchActive = false;
        _batchActiveChanged(false);
    }

    /// <summary>Tên mạng chỉ là thông tin phụ: đọc lỗi thì bỏ qua, không làm hỏng việc nhận ảnh.</summary>
    private static async Task<string> TryGetNetworkNameAsync(string ipAddress)
    {
        try
        {
            return await NetworkNameService.GetNetworkNameAsync(ipAddress) ?? "";
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[PhoneReceive] Không đọc được tên mạng: {ex}");
            return "";
        }
    }

    /// <summary>QRCoder tạo ảnh PNG thuần .NET (không cần System.Drawing). ECC mức M: chịu được khoảng 15% hư hỏng.</summary>
    private static byte[] CreateQrPng(string text)
    {
        using var generator = new QRCodeGenerator();
        using QRCodeData data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        return new PngByteQRCode(data).GetGraphic(pixelsPerModule: 10);
    }
}
