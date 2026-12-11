using ImageMerger.Helpers;
using ImageMerger.Models;
using ImageMerger.Services;
using Microsoft.UI.Xaml.Media;

namespace ImageMerger.ViewModels;

/// <summary>
/// Full-size view of one output page at a time, so users can tell similar thumbnails apart, with quick
/// rotate and crop for images. Pages are a snapshot of the list taken when the dialog opens; the list
/// cannot be reordered while it is modal.
/// </summary>
public sealed partial class ZoomViewModel : BindableBase, IDisposable
{
    // Sharp on a large window at 150% scaling without decoding at full camera resolution.
    private const uint RenderSize = 1600;

    private readonly ThumbnailService _thumbnailService;
    private readonly PdfThumbnailService _pdfThumbnailService;
    // Position is the page's place in the item's selected pages, needed to remove a page listed twice.
    private readonly List<(ImageItemViewModel Item, int? PdfPageIndex, int Position)> _pages = [];

    // Paging fast must not decode several full-resolution files at once.
    private readonly SemaphoreSlim _renderGate = new(1, 1);

    private CancellationTokenSource _cts = new();
    private int _index;
    private ImageSource? _image;
    private bool _isRendering;
    private bool _renderFailed;
    private bool _isCropping;

    public ZoomViewModel(
        IEnumerable<ImageItemViewModel> items,
        ImageItemViewModel start,
        ThumbnailService thumbnailService,
        PdfThumbnailService pdfThumbnailService)
    {
        _thumbnailService = thumbnailService;
        _pdfThumbnailService = pdfThumbnailService;

        foreach (ImageItemViewModel item in items)
        {
            if (item == start) _index = _pages.Count;

            if (!item.IsPdf)
            {
                _pages.Add((item, null, 0));
                continue;
            }

            // Page count is unknown until the PDF has loaded; its first page is still worth showing.
            IReadOnlyList<int> selected = item.SelectedPdfPages;
            if (selected.Count == 0) _pages.Add((item, 0, 0));
            for (int i = 0; i < selected.Count; i++) _pages.Add((item, selected[i], i));
        }

        PreviousCommand = new RelayCommand(() => GoTo(_index - 1), () => !IsCropping && _index > 0);
        NextCommand = new RelayCommand(() => GoTo(_index + 1), () => !IsCropping && _index < _pages.Count - 1);
        RotateLeftCommand = new RelayCommand(() => ChangeEdit(Current.Edit.Rotate(-90)));
        RotateRightCommand = new RelayCommand(() => ChangeEdit(Current.Edit.Rotate(90)));
        ResetEditCommand = new RelayCommand(() => ChangeEdit(ImageEdit.None), () => Current.IsEdited);
        DeleteCommand = new RelayCommand(DeleteCurrent, () => !IsCropping);

        ShowCurrent(usePlaceholder: true);
    }

    private ImageItemViewModel Current => _pages[_index].Item;

    public RelayCommand PreviousCommand { get; }

    public RelayCommand NextCommand { get; }

    public RelayCommand RotateLeftCommand { get; }

    public RelayCommand RotateRightCommand { get; }

    public RelayCommand ResetEditCommand { get; }

    public RelayCommand DeleteCommand { get; }

    /// <summary>Raised when the last page was deleted and there is nothing left to show.</summary>
    public event Action? Emptied;

    /// <summary>A PDF page is only dropped from the page range; an image removes the whole item.</summary>
    public string DeleteText => Localizer.Get(_pages[_index].PdfPageIndex is null ? "Zoom_DeleteImage" : "Zoom_DeletePdfPage");

    public string FileName => Current.DisplayName;

    public string PageCounterText => Localizer.Format("Zoom_PageCounter", _index + 1, _pages.Count);

    public bool CanEdit => Current.IsEditable;

    public bool ShowEditTools => CanEdit && !IsCropping;

    public bool IsNotCropping => !IsCropping;

    /// <summary>Crop saved on the current image, to place the crop frame where it was left.</summary>
    public CropRect CurrentCrop => Current.Edit.Crop;

    /// <summary>While cropping, the image is shown rotated but uncropped so the frame can grow back out.</summary>
    public bool IsCropping
    {
        get => _isCropping;
        private set
        {
            if (!SetProperty(ref _isCropping, value)) return;
            OnPropertiesChanged(nameof(ShowEditTools), nameof(IsNotCropping));
            PreviousCommand.NotifyCanExecuteChanged();
            NextCommand.NotifyCanExecuteChanged();
            DeleteCommand.NotifyCanExecuteChanged();
        }
    }

    public ImageSource? Image
    {
        get => _image;
        private set => SetProperty(ref _image, value);
    }

    public bool IsRendering
    {
        get => _isRendering;
        private set => SetProperty(ref _isRendering, value);
    }

    public bool RenderFailed
    {
        get => _renderFailed;
        private set => SetProperty(ref _renderFailed, value);
    }

    public void StartCrop()
    {
        if (!CanEdit || IsCropping) return;

        IsCropping = true;
        ShowCurrent(usePlaceholder: false);
    }

    public void ApplyCrop(CropRect crop)
    {
        if (!IsCropping) return;

        IsCropping = false;
        if (!ChangeEdit(Current.Edit.WithCrop(crop))) ShowCurrent(usePlaceholder: false);
    }

    public void CancelCrop()
    {
        if (!IsCropping) return;

        IsCropping = false;
        ShowCurrent(usePlaceholder: false);
    }

    public void Dispose() => _cts.Cancel();

    /// <returns>False when the edit is unchanged and nothing was re-rendered.</returns>
    private bool ChangeEdit(ImageEdit edit)
    {
        if (!CanEdit || edit == Current.Edit) return false;

        Current.SetEdit(edit);
        ResetEditCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CurrentCrop));
        ShowCurrent(usePlaceholder: false);
        return true;
    }

    private void DeleteCurrent()
    {
        (ImageItemViewModel item, int? pdfPageIndex, int position) = _pages[_index];

        if (pdfPageIndex is not null && item.TryRemovePdfPage(position))
        {
            _pages.RemoveAt(_index);
            // Later pages of the same PDF shift down one place in its page range.
            for (int i = _index; i < _pages.Count && _pages[i].Item == item; i++)
            {
                _pages[i] = _pages[i] with { Position = _pages[i].Position - 1 };
            }
        }
        else
        {
            // Goes through the list's own delete, so the undo bar works as for the row's Xoá button.
            item.RemoveCommand.Execute(null);
            _index = _pages.FindIndex(page => page.Item == item);
            _pages.RemoveAll(page => page.Item == item);
        }

        if (_pages.Count == 0)
        {
            Emptied?.Invoke();
            return;
        }

        ShowPage(Math.Min(_index, _pages.Count - 1));
    }

    private void GoTo(int index)
    {
        if (index < 0 || index >= _pages.Count || index == _index) return;

        ShowPage(index);
    }

    private void ShowPage(int index)
    {
        _index = index;
        PreviousCommand.NotifyCanExecuteChanged();
        NextCommand.NotifyCanExecuteChanged();
        ResetEditCommand.NotifyCanExecuteChanged();
        OnPropertiesChanged(nameof(CanEdit), nameof(ShowEditTools), nameof(CurrentCrop), nameof(DeleteText));
        ShowCurrent(usePlaceholder: true);
    }

    /// <param name="usePlaceholder">
    /// Show the list thumbnail while rendering. Off after an edit: the list thumbnail is re-rendered
    /// at the same time and may still show the old orientation.
    /// </param>
    private async void ShowCurrent(bool usePlaceholder)
    {
        OnPropertiesChanged(nameof(FileName), nameof(PageCounterText));

        _cts.Cancel();
        _cts = new CancellationTokenSource();
        CancellationToken token = _cts.Token;

        (ImageItemViewModel item, int? pdfPageIndex, _) = _pages[_index];
        ImageEdit edit = IsCropping ? item.Edit.WithCrop(CropRect.Full) : item.Edit;

        // The list thumbnail only matches the first page of a PDF.
        Image = usePlaceholder && pdfPageIndex is null or 0 ? item.Thumbnail : null;
        RenderFailed = false;
        IsRendering = true;

        try
        {
            await _renderGate.WaitAsync(token);
            try
            {
                token.ThrowIfCancellationRequested();
                byte[] png = pdfPageIndex is int pageIndex
                    ? (await _pdfThumbnailService.RenderPageAsync(item.Path, pageIndex, RenderSize, token)).EncodedPng
                    : (await Task.Run(() => _thumbnailService.CreateThumbnail(item.Path, RenderSize, edit, token), token)).EncodedPng;

                token.ThrowIfCancellationRequested();
                Image = await BitmapFactory.CreateAsync(png);
            }
            finally
            {
                _renderGate.Release();
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception)
        {
            // File moved or unreadable since it was added; export reports the real error.
            if (token.IsCancellationRequested) return;
            RenderFailed = Image is null;
        }

        if (!token.IsCancellationRequested) IsRendering = false;
    }
}
