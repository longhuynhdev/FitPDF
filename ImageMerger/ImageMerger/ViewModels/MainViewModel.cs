using System.Collections.ObjectModel;
using System.Collections.Specialized;
using ImageMerger.Helpers;
using ImageMerger.Models;
using ImageMerger.Services;
using ImageMerger.Services.Compression;
using ImageMerger.Services.Diagnostics;
using ImageMerger.Services.Export;
using ImageMerger.Services.PhoneReceive;
using Microsoft.UI.Xaml.Controls;

namespace ImageMerger.ViewModels;

public sealed partial class MainViewModel : BindableBase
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
    private readonly ClipboardImageService _clipboardImageService;

    // UI-thread only; no lock required.
    private readonly Queue<ImageItemViewModel> _thumbnailQueue = new();
    private bool _isProcessingThumbnails;

    // Honours the user's double-click speed setting, which is often slowed down for older users.
    private readonly long _doubleClickMs = new Windows.UI.ViewManagement.UISettings().DoubleClickTime;
    private ImageItemViewModel? _lastMovedItem;
    private long _lastMoveTicks;

    // One entry per user delete (a single row, or every row for "Remove all"), kept in ascending index order.
    private readonly Stack<List<(int Index, ImageItemViewModel Item)>> _deletedBatches = new();

    public MainViewModel(
        IFilePickerService filePickerService,
        ThumbnailService thumbnailService,
        PdfThumbnailService pdfThumbnailService,
        PdfExporter pdfExporter,
        ISizeEstimator sizeEstimator,
        PhoneReceiveServer phoneReceiveServer,
        ReceivedFileStore receivedFiles,
        ClipboardImageService clipboardImageService,
        SettingsService settings)
    {
        _receivedFiles = receivedFiles;
        _clipboardImageService = clipboardImageService;
        _filePickerService = filePickerService;
        _thumbnailService = thumbnailService;
        _pdfThumbnailService = pdfThumbnailService;

        Export = new ExportViewModel(filePickerService, pdfExporter, sizeEstimator, () => Items
            .SelectMany(item => item.GetSources())
            .ToList(), settings);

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
        // The list is locked during export to keep page order stable.
        UndoDeleteCommand = new RelayCommand(UndoDelete, () => !Export.IsExporting);
        Export.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ExportViewModel.IsExporting)) UndoDeleteCommand.NotifyCanExecuteChanged();
        };

        Items.CollectionChanged += OnItemsChanged;
    }

    public ObservableCollection<ImageItemViewModel> Items { get; } = [];

    public PhoneReceiveViewModel PhoneReceive { get; }

    public bool IsEmpty => Items.Count == 0;

    public bool HasItems => !IsEmpty;

    /// <summary>True while list thumbnails are still being read; until then new items have no pixel size.</summary>
    public bool IsLoadingThumbnails
    {
        get => _isProcessingThumbnails;
        private set => SetProperty(ref _isProcessingThumbnails, value);
    }

    public bool IsStatusOpen
    {
        get => _isStatusOpen;
        set
        {
            // The undo button lives on this InfoBar, so closing it ends the chance to undo.
            if (SetProperty(ref _isStatusOpen, value) && !value) ForgetDeletions();
        }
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

    public RelayCommand UndoDeleteCommand { get; }

    public bool CanUndoDelete => _deletedBatches.Count > 0;

    private async Task AddImagesAsync()
    {
        IReadOnlyList<string> paths;
        try
        {
            paths = await _filePickerService.PickImagesAsync();
        }
        catch (Exception ex)
        {
            // The picker is a system COM component and can fail (e.g. a broken shell extension in the folder).
            ErrorLog.Write(ex, "Open file picker", isFatal: false);
            ShowStatus(InfoBarSeverity.Error, Localizer.Get("Main_PickerFailed"), Localizer.Get("Main_PickerFailedDetail"));
            return;
        }
        AddFiles(paths);
    }

    public void ShowDropFailed() =>
        ShowStatus(InfoBarSeverity.Warning, Localizer.Get("Main_DropFailed"), Localizer.Get("Main_DropFailedDetail"));

    public IReadOnlyList<ImageItemViewModel> AddFiles(IReadOnlyList<string> paths, bool isFromPhone = false, int? insertIndex = null)
    {
        var unsupported = paths.Where(p => !SupportedFormats.IsSupportedInput(p)).ToList();
        if (unsupported.Count > 0)
        {
            ShowStatus(
                InfoBarSeverity.Warning,
                Localizer.Plural("Main_SkippedUnsupported", unsupported.Count),
                string.Join(", ", unsupported.Select(Path.GetFileName)));
        }

        // Picker and Explorer do not preserve selection order; natural-sort by filename.
        var newItems = paths
            .Where(SupportedFormats.IsSupportedInput)
            .OrderBy(Path.GetFileName, NaturalStringComparer.Instance)
            .Select(path => new ImageItemViewModel(path, MoveItem, RemoveItem, OnItemPagesChanged, OnItemEdited, isFromPhone))
            .ToList();

        int index = Math.Clamp(insertIndex ?? Items.Count, 0, Items.Count);
        foreach (var item in newItems)
        {
            Items.Insert(index++, item);
            _thumbnailQueue.Enqueue(item);
        }

        _ = ProcessThumbnailQueueAsync();
        return newItems;
    }

    /// <summary>Adds the files or the image currently on the clipboard at <paramref name="insertIndex"/>, or to the end of the list.</summary>
    public async Task<IReadOnlyList<ImageItemViewModel>> PasteAsync(int? insertIndex = null)
    {
        IReadOnlyList<string> paths;
        try
        {
            paths = await _clipboardImageService.GetPathsAsync();
        }
        catch (Exception)
        {
            // Clipboard data comes from any app: it may be locked by its owner or hold a bitmap WIC cannot decode.
            ShowStatus(InfoBarSeverity.Warning, Localizer.Get("Main_PasteFailed"), Localizer.Get("Main_PasteFailedDetail"));
            return [];
        }

        if (paths.Count == 0)
        {
            ShowStatus(
                InfoBarSeverity.Informational,
                Localizer.Get("Main_NothingToPaste"),
                Localizer.Get("Main_NothingToPasteDetail"));
            return [];
        }

        return AddFiles(paths, insertIndex: insertIndex);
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

        ShowStatus(InfoBarSeverity.Success, Localizer.Format("Main_ReceivedFromPhone", FormatPhoneCounts(images, pdfs)), "");
        // Assign after ShowStatus, which resets the phone counters.
        _phoneImageCount = images;
        _phonePdfCount = pdfs;
    }

    private static string FormatPhoneCounts(int images, int pdfs) => (images, pdfs) switch
    {
        (_, 0) => Localizer.Plural("Main_PhoneImages", images),
        (0, _) => Localizer.Plural("Main_PhonePdfs", pdfs),
        _ => $"{Localizer.Plural("Main_PhoneImages", images)}, {Localizer.Plural("Main_PhonePdfs", pdfs)}",
    };

    // Process thumbnails sequentially so only one full-resolution source is decoded in RAM at a time.
    private async Task ProcessThumbnailQueueAsync()
    {
        if (IsLoadingThumbnails) return;
        IsLoadingThumbnails = true;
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
                    Items.Remove(item);
                    _receivedFiles.TryDelete(item.Path);
                    unreadable.Add(item.DisplayName);
                }
            }
        }
        finally
        {
            IsLoadingThumbnails = false;
        }

        if (unreadable.Count > 0)
        {
            ShowStatus(
                InfoBarSeverity.Warning,
                Localizer.Plural("Main_SkippedUnreadable", unreadable.Count),
                string.Join(", ", unreadable));
        }
    }

    public ExportViewModel Export { get; }

    public PreviewViewModel CreatePreview() => new(this, _thumbnailService, _pdfThumbnailService);

    public ZoomViewModel CreateZoom(ImageItemViewModel start) => new(Items, start, _thumbnailService, _pdfThumbnailService);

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

    private void RemoveItem(ImageItemViewModel item)
    {
        int index = Items.IndexOf(item);
        if (index < 0) return;

        Items.RemoveAt(index);
        PushDeleted([(index, item)]);
    }

    private void PushDeleted(List<(int Index, ImageItemViewModel Item)> batch)
    {
        _deletedBatches.Push(batch);
        ShowUndoStatus();
    }

    private void UndoDelete()
    {
        if (!_deletedBatches.TryPop(out var batch)) return;

        // Ascending order, so each saved index is valid once the rows before it are back.
        // Clamp because rows may have been removed by other means since this delete.
        foreach (var (index, item) in batch)
        {
            Items.Insert(Math.Clamp(index, 0, Items.Count), item);
            // Rows deleted before their thumbnail finished were dropped from the queue.
            if (item.Thumbnail is null) _thumbnailQueue.Enqueue(item);
        }
        _ = ProcessThumbnailQueueAsync();

        ShowUndoStatus();
    }

    private void ShowUndoStatus()
    {
        OnPropertyChanged(nameof(CanUndoDelete));

        int count = _deletedBatches.Sum(b => b.Count);
        if (count == 0)
        {
            IsStatusOpen = false;
            return;
        }

        string title = count == 1
            ? Localizer.Format("Main_RemovedOne", _deletedBatches.Peek()[0].Item.DisplayName)
            : Localizer.Format("Main_RemovedMany", count);
        SetStatus(InfoBarSeverity.Informational, title, "");
    }

    // Phone temp files are deleted only here, once undo is no longer possible. Not in CollectionChanged,
    // since drag-reorder emits Remove + Insert.
    private void ForgetDeletions()
    {
        if (_deletedBatches.Count == 0) return;

        foreach (var batch in _deletedBatches)
        {
            foreach (var (_, item) in batch) _receivedFiles.TryDelete(item.Path);
        }
        _deletedBatches.Clear();
        OnPropertyChanged(nameof(CanUndoDelete));
    }

    private void OnItemPagesChanged(ImageItemViewModel item)
    {
        UpdatePageNumbers();
        Export.SetPageRangeErrors(Items.Any(i => i.HasPageRangeError));
    }

    private void OnItemEdited(ImageItemViewModel item)
    {
        Export.NotifySourcesChanged();
        _ = item.RefreshEditedThumbnailAsync(_thumbnailService);
    }

    private void SortByName() =>
        ApplyOrder(Items.OrderBy(i => i.DisplayName, NaturalStringComparer.Instance));

    private void SortByDate() =>
        ApplyOrder(Items.OrderBy(i => i.LastWriteTime));

    private void ClearAll()
    {
        var batch = Items.Select((item, index) => (index, item)).ToList();
        Items.Clear();
        _thumbnailQueue.Clear();
        PushDeleted(batch);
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

    // Any other message replaces the undo InfoBar, so it also ends the chance to undo.
    private void ShowStatus(InfoBarSeverity severity, string title, string message)
    {
        ForgetDeletions();
        SetStatus(severity, title, message);
    }

    private void SetStatus(InfoBarSeverity severity, string title, string message)
    {
        _phoneImageCount = 0;
        _phonePdfCount = 0;
        StatusSeverity = severity;
        StatusTitle = title;
        StatusMessage = message;
        IsStatusOpen = true;
    }
}
