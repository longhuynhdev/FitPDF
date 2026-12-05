using System.Collections.ObjectModel;
using System.Collections.Specialized;
using ImageMerger.Helpers;
using ImageMerger.Models;
using ImageMerger.Services;
using ImageMerger.Services.Compression;
using ImageMerger.Services.Export;
using ImageMerger.Services.PhoneReceive;
using Microsoft.UI.Xaml.Controls;

namespace ImageMerger.ViewModels;

public sealed class MainViewModel : BindableBase
{
    private bool _isStatusOpen;
    private string _statusTitle = "";
    private string _statusMessage = "";
    private InfoBarSeverity _statusSeverity;

    // Accumulated counts while the "received from phone" InfoBar remains open.
    private int _phoneImageCount;
    private int _phonePdfCount;

    private readonly IFilePickerService _filePickerService;
    private readonly ThumbnailService _thumbnailService;
    private readonly PdfThumbnailService _pdfThumbnailService;
    private readonly ReceivedFileStore _receivedFiles;

    // UI-thread only; no lock required.
    private readonly Queue<ImageItemViewModel> _thumbnailQueue = new();
    private bool _isProcessingThumbnails;

    // Honours the user's double-click speed setting, which is often slowed down for older users.
    private readonly long _doubleClickMs = new Windows.UI.ViewManagement.UISettings().DoubleClickTime;
    private ImageItemViewModel? _lastMovedItem;
    private long _lastMoveTicks;

    public MainViewModel(
        IFilePickerService filePickerService,
        ThumbnailService thumbnailService,
        PdfThumbnailService pdfThumbnailService,
        PdfExporter pdfExporter,
        ISizeEstimator sizeEstimator,
        PhoneReceiveServer phoneReceiveServer,
        ReceivedFileStore receivedFiles)
    {
        _receivedFiles = receivedFiles;
        _filePickerService = filePickerService;
        _thumbnailService = thumbnailService;
        _pdfThumbnailService = pdfThumbnailService;

        Export = new ExportViewModel(filePickerService, pdfExporter, sizeEstimator, () => Items
            .SelectMany(item => item.GetSources())
            .ToList());

        PhoneReceive = new PhoneReceiveViewModel(
            phoneReceiveServer,
            addFile: AddFileFromPhone,
            // Pause estimates while phone files arrive sequentially, then estimate once per batch.
            batchActiveChanged: isActive =>
            {
                if (isActive) Export.PauseEstimates();
                else Export.ResumeEstimates();
            });

        AddImagesCommand = new AsyncRelayCommand(AddImagesAsync);
        SortByNameCommand = new RelayCommand(SortByName, () => HasItems);
        SortByDateCommand = new RelayCommand(SortByDate, () => HasItems);
        ClearAllCommand = new RelayCommand(ClearAll, () => HasItems);

        Items.CollectionChanged += OnItemsChanged;
    }

    public ObservableCollection<ImageItemViewModel> Items { get; } = [];

    public PhoneReceiveViewModel PhoneReceive { get; }

    public bool IsEmpty => Items.Count == 0;

    public bool HasItems => !IsEmpty;

    public bool IsStatusOpen
    {
        get => _isStatusOpen;
        set => SetProperty(ref _isStatusOpen, value);
    }

    public string StatusTitle
    {
        get => _statusTitle;
        set => SetProperty(ref _statusTitle, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    public InfoBarSeverity StatusSeverity
    {
        get => _statusSeverity;
        set => SetProperty(ref _statusSeverity, value);
    }

    public AsyncRelayCommand AddImagesCommand { get; }

    public RelayCommand SortByNameCommand { get; }

    public RelayCommand SortByDateCommand { get; }

    public RelayCommand ClearAllCommand { get; }

    private async Task AddImagesAsync()
    {
        IReadOnlyList<string> paths = await _filePickerService.PickImagesAsync();
        AddFiles(paths);
    }

    public void AddFiles(IReadOnlyList<string> paths, bool isFromPhone = false, int? insertIndex = null)
    {
        var unsupported = paths.Where(p => !SupportedFormats.IsSupportedInput(p)).ToList();
        if (unsupported.Count > 0)
        {
            ShowStatus(
                InfoBarSeverity.Warning,
                $"Đã bỏ qua {unsupported.Count} file không được hỗ trợ",
                string.Join(", ", unsupported.Select(Path.GetFileName)));
        }

        // Picker and Explorer do not preserve selection order; natural-sort by filename.
        var newItems = paths
            .Where(SupportedFormats.IsSupportedInput)
            .OrderBy(Path.GetFileName, NaturalStringComparer.Instance)
            .Select(path => new ImageItemViewModel(path, MoveItem, RemoveItem, OnItemPagesChanged, isFromPhone))
            .ToList();

        int index = Math.Clamp(insertIndex ?? Items.Count, 0, Items.Count);
        foreach (var item in newItems)
        {
            Items.Insert(index++, item);
            _thumbnailQueue.Enqueue(item);
        }

        _ = ProcessThumbnailQueueAsync();
    }

    private void AddFileFromPhone(string path)
    {
        AddFiles((string[])[path], isFromPhone: true);
        if (!SupportedFormats.IsSupportedInput(path)) return;

        bool isCounting = IsStatusOpen && _phoneImageCount + _phonePdfCount > 0;
        int images = isCounting ? _phoneImageCount : 0;
        int pdfs = isCounting ? _phonePdfCount : 0;
        if (SupportedFormats.IsPdf(path)) pdfs++;
        else images++;

        ShowStatus(InfoBarSeverity.Success, $"Đã nhận {FormatPhoneCounts(images, pdfs)} từ điện thoại", "");
        // Assign after ShowStatus, which resets the phone counters.
        _phoneImageCount = images;
        _phonePdfCount = pdfs;
    }

    private static string FormatPhoneCounts(int images, int pdfs) => (images, pdfs) switch
    {
        (_, 0) => $"{images} ảnh",
        (0, _) => $"{pdfs} file PDF",
        _ => $"{images} ảnh, {pdfs} file PDF",
    };

    // Process thumbnails sequentially so only one full-resolution source is decoded in RAM at a time.
    private async Task ProcessThumbnailQueueAsync()
    {
        if (_isProcessingThumbnails) return;
        _isProcessingThumbnails = true;
        var unreadable = new List<string>();
        try
        {
            while (_thumbnailQueue.TryDequeue(out var item))
            {
                if (!Items.Contains(item)) continue;
                bool loaded = await item.LoadThumbnailAsync(_thumbnailService, _pdfThumbnailService, CancellationToken.None);
                // Drop unreadable files so they never reach export, where one bad file would fail the whole PDF.
                if (!loaded && Items.Contains(item))
                {
                    RemoveItem(item);
                    unreadable.Add(item.DisplayName);
                }
            }
        }
        finally
        {
            _isProcessingThumbnails = false;
        }

        if (unreadable.Count > 0)
        {
            ShowStatus(
                InfoBarSeverity.Warning,
                $"Đã bỏ qua {unreadable.Count} file không đọc được (file hỏng hoặc có mật khẩu)",
                string.Join(", ", unreadable));
        }
    }

    public ExportViewModel Export { get; }

    /// <summary>Raised after a row is moved by its buttons or context menu, so the view can keep it in sight.</summary>
    public event Action<ImageItemViewModel, MoveTarget>? ItemMoved;

    private void MoveItem(ImageItemViewModel item, MoveTarget target)
    {
        // A moved row slides away from under a still pointer, so the second click of a double-click
        // lands on the neighbour's button and would swap the two rows straight back.
        long now = Environment.TickCount64;
        bool isDoubleClickTail = item != _lastMovedItem && now - _lastMoveTicks < _doubleClickMs;
        if (isDoubleClickTail) return;

        int index = Items.IndexOf(item);
        if (index < 0) return;

        switch (target)
        {
            // Shift the neighbour instead of the clicked item: the clicked row (and its focused button)
            // stays alive and slides into place, so pressing the same key again keeps moving the same item.
            case MoveTarget.Up when index > 0:
                MoveByRemoveInsert(index - 1, index);
                break;
            case MoveTarget.Down when index < Items.Count - 1:
                MoveByRemoveInsert(index + 1, index);
                break;
            case MoveTarget.Top when index > 0:
                MoveByRemoveInsert(index, 0);
                break;
            case MoveTarget.Bottom when index < Items.Count - 1:
                MoveByRemoveInsert(index, Items.Count - 1);
                break;
            default:
                return;
        }

        _lastMovedItem = item;
        _lastMoveTicks = now;
        ItemMoved?.Invoke(item, target);
    }

    // ListView rebuilds every row on ObservableCollection.Move (the whole list blinks and focus is lost);
    // Remove + Insert only animates the rows involved, like drag-reorder does.
    private void MoveByRemoveInsert(int from, int to)
    {
        ImageItemViewModel moving = Items[from];
        Items.RemoveAt(from);
        Items.Insert(to, moving);
    }

    // Delete phone temp files here rather than in CollectionChanged, since drag-reorder emits Remove + Insert.
    private void RemoveItem(ImageItemViewModel item)
    {
        Items.Remove(item);
        _receivedFiles.TryDelete(item.Path);
    }

    private void OnItemPagesChanged(ImageItemViewModel item)
    {
        UpdatePageNumbers();
        Export.SetPageRangeErrors(Items.Any(i => i.HasPageRangeError));
    }

    private void SortByName() =>
        ApplyOrder(Items.OrderBy(i => i.DisplayName, NaturalStringComparer.Instance));

    private void SortByDate() =>
        ApplyOrder(Items.OrderBy(i => i.LastWriteTime));

    private void ClearAll()
    {
        var paths = Items.Select(i => i.Path).ToList();
        Items.Clear();
        _thumbnailQueue.Clear();
        foreach (string path in paths) _receivedFiles.TryDelete(path);
    }

    public void CleanupOnExit() => _receivedFiles.Clear();

    // Reorder via Move() instead of clear/re-add to preserve loaded thumbnails.
    private void ApplyOrder(IEnumerable<ImageItemViewModel> ordered)
    {
        var target = ordered.ToList();
        for (int i = 0; i < target.Count; i++)
        {
            int current = Items.IndexOf(target[i]);
            if (current != i) Items.Move(current, i);
        }
    }

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        OnPropertiesChanged(nameof(IsEmpty), nameof(HasItems));
        SortByNameCommand.NotifyCanExecuteChanged();
        SortByDateCommand.NotifyCanExecuteChanged();
        ClearAllCommand.NotifyCanExecuteChanged();
        Export.SetPageRangeErrors(Items.Any(i => i.HasPageRangeError));
        Export.SetItems(Items.Count, Items.FirstOrDefault()?.Path);

        for (int i = 0; i < Items.Count; i++)
        {
            Items[i].IsFirst = i == 0;
            Items[i].IsLast = i == Items.Count - 1;
        }
        UpdatePageNumbers();
    }

    private void UpdatePageNumbers()
    {
        int nextPage = 1;
        foreach (ImageItemViewModel item in Items)
        {
            item.SetFirstPage(nextPage);
            nextPage += item.PageCount;
        }
        Export.SetPageCount(nextPage - 1);
    }

    private void ShowStatus(InfoBarSeverity severity, string title, string message)
    {
        _phoneImageCount = 0;
        _phonePdfCount = 0;
        StatusSeverity = severity;
        StatusTitle = title;
        StatusMessage = message;
        IsStatusOpen = true;
    }
}
