using ImageMerger.Helpers;
using ImageMerger.Services;
using Microsoft.UI.Xaml.Media;

namespace ImageMerger.ViewModels;

/// <summary>
/// Full-size view of one output page at a time, so users can tell similar thumbnails apart.
/// Pages are a snapshot of the list taken when the dialog opens; the list cannot be reordered while it is modal.
/// </summary>
public sealed partial class ZoomViewModel : BindableBase, IDisposable
{
    // Sharp on a large window at 150% scaling without decoding at full camera resolution.
    private const uint RenderSize = 1600;

    private readonly ThumbnailService _thumbnailService;
    private readonly PdfThumbnailService _pdfThumbnailService;
    private readonly IReadOnlyList<(ImageItemViewModel Item, int? PdfPageIndex)> _pages;

    // Paging fast must not decode several full-resolution files at once.
    private readonly SemaphoreSlim _renderGate = new(1, 1);

    private CancellationTokenSource _cts = new();
    private int _index;
    private ImageSource? _image;
    private bool _isRendering;
    private bool _renderFailed;

    public ZoomViewModel(
        IEnumerable<ImageItemViewModel> items,
        ImageItemViewModel start,
        ThumbnailService thumbnailService,
        PdfThumbnailService pdfThumbnailService)
    {
        _thumbnailService = thumbnailService;
        _pdfThumbnailService = pdfThumbnailService;

        var pages = new List<(ImageItemViewModel, int?)>();
        foreach (ImageItemViewModel item in items)
        {
            if (item == start) _index = pages.Count;

            if (!item.IsPdf)
            {
                pages.Add((item, null));
                continue;
            }

            // Page count is unknown until the PDF has loaded; its first page is still worth showing.
            IReadOnlyList<int> selected = item.SelectedPdfPages;
            if (selected.Count == 0) pages.Add((item, 0));
            foreach (int pdfPageIndex in selected) pages.Add((item, pdfPageIndex));
        }
        _pages = pages;

        PreviousCommand = new RelayCommand(() => GoTo(_index - 1), () => _index > 0);
        NextCommand = new RelayCommand(() => GoTo(_index + 1), () => _index < _pages.Count - 1);

        ShowCurrent();
    }

    public RelayCommand PreviousCommand { get; }

    public RelayCommand NextCommand { get; }

    public string FileName => _pages[_index].Item.DisplayName;

    public string PageCounterText => Localizer.Format("Zoom_PageCounter", _index + 1, _pages.Count);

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

    public void Dispose() => _cts.Cancel();

    private void GoTo(int index)
    {
        if (index < 0 || index >= _pages.Count || index == _index) return;

        _index = index;
        PreviousCommand.NotifyCanExecuteChanged();
        NextCommand.NotifyCanExecuteChanged();
        ShowCurrent();
    }

    private async void ShowCurrent()
    {
        OnPropertiesChanged(nameof(FileName), nameof(PageCounterText));

        _cts.Cancel();
        _cts = new CancellationTokenSource();
        CancellationToken token = _cts.Token;

        (ImageItemViewModel item, int? pdfPageIndex) = _pages[_index];

        // The list thumbnail is a blurry but instant placeholder; it only matches the first page of a PDF.
        Image = pdfPageIndex is null or 0 ? item.Thumbnail : null;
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
                    : (await Task.Run(() => _thumbnailService.CreateThumbnail(item.Path, RenderSize, token), token)).EncodedPng;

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
