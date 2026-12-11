using System.Diagnostics;
using ImageMerger.Helpers;
using ImageMerger.Services;
using ImageMerger.Services.Diagnostics;
using ImageMerger.Services.PhoneReceive;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;
using QRCoder;

namespace ImageMerger.ViewModels;

/// <summary>
/// Manages the phone upload server, QR code generation, and batching of incoming files.
/// The server stays running after the dialog closes until app exit or explicit stop.
/// </summary>
public sealed partial class PhoneReceiveViewModel : BindableBase
{
    // Quiet window before treating a burst of incoming uploads as finished.
    private static readonly TimeSpan BatchQuietPeriod = TimeSpan.FromSeconds(3);

    // Long enough to scan the QR and tap the link, short enough that a blocked phone is not left on a blank page.
    private static readonly TimeSpan ConnectionHelpDelay = TimeSpan.FromSeconds(20);

    private readonly PhoneReceiveServer _server;
    private readonly Action<string> _addFile;
    private readonly Action<bool> _batchActiveChanged;
    private readonly DispatcherQueue _dispatcherQueue;
    private readonly DispatcherQueueTimer _batchTimer;
    private readonly DispatcherQueueTimer _connectionHelpTimer;
    private bool _isBatchActive;
    private bool _isPhoneConnected;
    private bool _showConnectionHelp;

    private ImageSource? _qrCode;
    private string _url = "";
    private string _networkName = "";
    private string _errorMessage = "";
    private bool _isStarting;
    private bool _isRunning;
    private Task _startTask = Task.CompletedTask;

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

        _connectionHelpTimer = _dispatcherQueue.CreateTimer();
        _connectionHelpTimer.Interval = ConnectionHelpDelay;
        _connectionHelpTimer.IsRepeating = false;
        _connectionHelpTimer.Tick += (_, _) => ShowConnectionHelp = IsRunning && !IsPhoneConnected;

        _server.FileReceived += OnFileReceived;
        _server.PageServed += OnPageServed;
        StopCommand = new AsyncRelayCommand(StopAsync, () => IsRunning);
    }

    /// <summary>Raised on the UI thread after each received file is added (auto-closes the QR dialog).</summary>
    public event EventHandler? FileArrived;

    public AsyncRelayCommand StopCommand { get; }

    public ImageSource? QrCode
    {
        get => _qrCode;
        private set => SetProperty(ref _qrCode, value);
    }

    public string Url
    {
        get => _url;
        private set
        {
            if (SetProperty(ref _url, value)) OnPropertyChanged(nameof(HasUrl));
        }
    }

    public bool HasUrl => Url.Length > 0;

    public string NetworkName
    {
        get => _networkName;
        private set
        {
            if (SetProperty(ref _networkName, value)) OnPropertyChanged(nameof(HasNetworkName));
        }
    }

    public bool HasNetworkName => NetworkName.Length > 0;

    public string ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value)) OnPropertyChanged(nameof(HasError));
        }
    }

    public bool HasError => ErrorMessage.Length > 0;

    /// <summary>A phone has loaded the upload page since the dialog last opened.</summary>
    public bool IsPhoneConnected
    {
        get => _isPhoneConnected;
        private set => SetProperty(ref _isPhoneConnected, value);
    }

    /// <summary>No phone has loaded the page a while after the QR appeared: show the troubleshooting checklist.</summary>
    public bool ShowConnectionHelp
    {
        get => _showConnectionHelp;
        private set => SetProperty(ref _showConnectionHelp, value);
    }

    public bool IsStarting
    {
        get => _isStarting;
        private set => SetProperty(ref _isStarting, value);
    }

    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            if (SetProperty(ref _isRunning, value)) StopCommand.NotifyCanExecuteChanged();
        }
    }

    public Task StartAsync()
    {
        // Dialog reopened while Kestrel is still starting: join that start instead of running a second one.
        if (IsStarting) return _startTask;
        return _startTask = StartCoreAsync();
    }

    private async Task StartCoreAsync()
    {
        ErrorMessage = "";
        QrCode = null;
        Url = "";
        NetworkName = "";
        IsPhoneConnected = false;
        ShowConnectionHelp = false;
        _connectionHelpTimer.Stop();
        IsStarting = true;
        try
        {
            // Kestrel startup (loading ~55 ASP.NET Core DLLs) and QR encoding run off the UI thread,
            // so the dialog and its ProgressRing stay responsive. BitmapImage must still be created on the UI thread.
            (Uri? url, byte[]? qrPng) = await Task.Run(async () =>
            {
                Uri? startedUrl = await _server.StartAsync();
                return (startedUrl, startedUrl is null ? null : CreateQrPng(startedUrl.ToString()));
            });
            if (url is null || qrPng is null)
            {
                IsRunning = false;
                ErrorMessage = Localizer.Get("Phone_NoNetwork");
                return;
            }

            IsRunning = true;
            Url = url.ToString();
            QrCode = await BitmapFactory.CreateAsync(qrPng);
            _connectionHelpTimer.Start();
            NetworkName = await TryGetNetworkNameAsync(url.Host);
        }
        catch (Exception ex)
        {
            IsRunning = false;
            ErrorMessage = Localizer.Format("Phone_StartFailed", ex.Message);
        }
        finally
        {
            IsStarting = false;
        }
    }

    private async Task StopAsync()
    {
        // Wait for any in-flight startup so the server isn't left running after StopAsync completes.
        try
        {
            await _startTask;
            await _server.StopAsync();
        }
        catch (Exception ex)
        {
            // Still reset the UI: the token dies with the app, and leaving the receiving state stuck would be worse.
            ErrorLog.Write(ex, "Stop phone receive server", isFatal: false);
        }
        IsRunning = false;
        _connectionHelpTimer.Stop();
        ShowConnectionHelp = false;
        IsPhoneConnected = false;
        EndBatch();
    }

    private void OnPageServed(object? sender, EventArgs e)
    {
        _dispatcherQueue.TryEnqueue(() =>
        {
            _connectionHelpTimer.Stop();
            ShowConnectionHelp = false;
            IsPhoneConnected = true;
        });
    }

    private void OnFileReceived(object? sender, string path)
    {
        _dispatcherQueue.TryEnqueue(() =>
        {
            // Mark batch active before adding so size estimation is deferred until the burst ends.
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

    private static async Task<string> TryGetNetworkNameAsync(string ipAddress)
    {
        try
        {
            return await NetworkNameService.GetNetworkNameAsync(ipAddress) ?? "";
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[PhoneReceive] Could not read network name: {ex}");
            return "";
        }
    }

    private static byte[] CreateQrPng(string text)
    {
        using var generator = new QRCodeGenerator();
        using QRCodeData data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        return new PngByteQRCode(data).GetGraphic(pixelsPerModule: 10);
    }
}
