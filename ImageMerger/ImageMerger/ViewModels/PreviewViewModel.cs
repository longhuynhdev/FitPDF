using System.ComponentModel;
using ImageMerger.Helpers;
using ImageMerger.Models;
using ImageMerger.Services;
using ImageMerger.Services.Export;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace ImageMerger.ViewModels;

/// <summary>One output page in the layout preview, scaled to display units.</summary>
public sealed partial class PreviewPageViewModel : BindableBase
{
    private readonly int _pixelWidth;
    private readonly int _pixelHeight;
    private PageGeometry _geometry;
    private double _displayScale = 1;
    private ImageSource? _thumbnail;
    private bool _renderFailed;
    private double _pageWidth;
    private double _pageHeight;
    private Thickness _imageMargin;
    private double _imageWidth;
    private double _imageHeight;

    private PreviewPageViewModel(string caption, ImageSource? thumbnail, int pixelWidth, int pixelHeight)
    {
        Caption = caption;
        _thumbnail = thumbnail;
        _pixelWidth = pixelWidth;
        _pixelHeight = pixelHeight;
    }

    public static PreviewPageViewModel ForImage(ImageItemViewModel item, int pageNumber) =>
        new(Localizer.Format("Preview_PageLabel", pageNumber), item.Thumbnail, item.Source?.PixelWidth ?? 0, item.Source?.PixelHeight ?? 0)
        {
            ImagePath = item.Path,
            ImageEdit = item.Edit,
        };

    public static PreviewPageViewModel ForPdfPage(ImageItemViewModel item, int pdfPageIndex, int pageNumber)
    {
        var page = new PreviewPageViewModel(Localizer.Format("Preview_PageLabel", pageNumber), null, 0, 0)
        {
            PdfPath = item.Path,
            PdfPageIndex = pdfPageIndex,
        };

        // Real size is known only after rendering; until then show an A4 portrait placeholder.
        page._geometry = FullPage(PageLayout.A4ShortSide, PageLayout.A4LongSide);
        return page;
    }

    /// <summary>Set for pages copied from a source PDF; those keep their own size regardless of page mode.</summary>
    public string? PdfPath { get; private init; }

    public int PdfPageIndex { get; private init; }

    /// <summary>Set for image pages; re-rendered sharper than the list thumbnail when scrolled into view.</summary>
    public string? ImagePath { get; private init; }

    public ImageEdit? ImageEdit { get; private init; }

    public bool IsThumbnailRequested { get; set; }

    /// <summary>False once the view recycles this page's element, so a queued render can be skipped.</summary>
    public bool IsRealized { get; set; }

    public bool RenderFailed
    {
        get => _renderFailed;
        set
        {
            if (SetProperty(ref _renderFailed, value)) OnPropertyChanged(nameof(ShowSpinner));
        }
    }

    /// <summary>A blank white page would look like a real empty page, so show progress until there is content.</summary>
    public bool ShowSpinner => _thumbnail is null && !_renderFailed;

    public string Caption { get; }

    public ImageSource? Thumbnail
    {
        get => _thumbnail;
        set
        {
            if (SetProperty(ref _thumbnail, value)) OnPropertyChanged(nameof(ShowSpinner));
        }
    }

    public double PageWidth
    {
        get => _pageWidth;
        private set => SetProperty(ref _pageWidth, value);
    }

    public double PageHeight
    {
        get => _pageHeight;
        private set => SetProperty(ref _pageHeight, value);
    }

    public Thickness ImageMargin
    {
        get => _imageMargin;
        private set => SetProperty(ref _imageMargin, value);
    }

    public double ImageWidth
    {
        get => _imageWidth;
        private set => SetProperty(ref _imageWidth, value);
    }

    public double ImageHeight
    {
        get => _imageHeight;
        private set => SetProperty(ref _imageHeight, value);
    }

    public double PageWidthPoints => _geometry.PageWidth;

    /// <param name="maxWidth">Export downscales wider images first, which changes page size in <see cref="PageMode.Original"/>.</param>
    public void SetPageMode(PageMode mode, int? maxWidth)
    {
        if (PdfPath is not null) return;

        int width = _pixelWidth;
        int height = _pixelHeight;
        if (maxWidth is int limit && width > limit)
        {
            height = (int)Math.Round((double)height * limit / width);
            width = limit;
        }
        _geometry = PageLayout.ForImage(width, height, mode);
    }

    public void SetPdfPageSize(double widthPoints, double heightPoints)
    {
        _geometry = FullPage(widthPoints, heightPoints);
        UpdateDisplay();
    }

    public void SetDisplayScale(double scale)
    {
        _displayScale = scale;
        UpdateDisplay();
    }

    private static PageGeometry FullPage(double width, double height) => new(width, height, 0, 0, width, height);

    private void UpdateDisplay()
    {
        PageGeometry g = _geometry;
        double s = _displayScale;

        // PDF measures Y from the bottom; XAML margins measure from the top.
        double top = g.PageHeight - g.ImageY - g.ImageHeight;
        PageWidth = g.PageWidth * s;
        PageHeight = g.PageHeight * s;
        ImageMargin = new Thickness(g.ImageX * s, top * s, 0, 0);
        ImageWidth = g.ImageWidth * s;
        ImageHeight = g.ImageHeight * s;
    }
}

/// <summary>
/// Layout preview built from list thumbnails and <see cref="PageLayout"/>. Pages are built only after the list
/// has finished reading its files, since items still loading have no pixel size and would get a wrong page shape.
/// Each page is re-rendered sharper only when scrolled into view, so large lists and PDFs stay cheap.
/// Shows page shapes, not compression quality.
/// </summary>
public sealed partial class PreviewViewModel : BindableBase, IDisposable
{
    // About 1.5x the A4 display width, so pages stay sharp at 150% display scaling.
    private const uint RenderSize = 560;

    // Display width of an A4 portrait page. All pages share one scale so relative sizes stay true.
    private const double BaseDisplayScale = 360 / PageLayout.A4ShortSide;

    // Room inside the dialog's scroll area; wider pages (large images in original size) shrink the whole preview.
    private const double MaxDisplayWidth = 620;

    private readonly MainViewModel _owner;
    private readonly ThumbnailService _thumbnailService;
    private readonly PdfThumbnailService _pdfThumbnailService;
    private readonly CancellationTokenSource _cts = new();

    // Each render reopens the file; one at a time keeps fast scrolling from piling up parallel renders.
    private readonly SemaphoreSlim _renderGate = new(1, 1);

    private IReadOnlyList<PreviewPageViewModel> _pages = Array.Empty<PreviewPageViewModel>();

    public PreviewViewModel(MainViewModel owner, ThumbnailService thumbnailService, PdfThumbnailService pdfThumbnailService)
    {
        _owner = owner;
        _thumbnailService = thumbnailService;
        _pdfThumbnailService = pdfThumbnailService;
        Export = owner.Export;

        if (!IsLoading) RebuildPages();
        _owner.PropertyChanged += OnOwnerPropertyChanged;
        Export.PropertyChanged += OnExportPropertyChanged;
    }

    public ExportViewModel Export { get; }

    public bool IsLoading => _owner.IsLoadingThumbnails;

    public bool IsReady => !IsLoading;

    public IReadOnlyList<PreviewPageViewModel> Pages
    {
        get => _pages;
        private set => SetProperty(ref _pages, value);
    }

    /// <summary>Called by the view when a page is realized; renders each page once.</summary>
    public async void RequestThumbnail(PreviewPageViewModel page)
    {
        page.IsRealized = true;
        if (page.IsThumbnailRequested) return;
        page.IsThumbnailRequested = true;

        CancellationToken token = _cts.Token;
        try
        {
            await _renderGate.WaitAsync(token);
            try
            {
                // Scrolled past while queued: skip it so the page now on screen is not kept waiting.
                if (!page.IsRealized)
                {
                    page.IsThumbnailRequested = false;
                    return;
                }

                if (page.PdfPath is not null)
                {
                    PdfPageRender render = await _pdfThumbnailService.RenderPageAsync(
                        page.PdfPath, page.PdfPageIndex, RenderSize, token);
                    page.SetPdfPageSize(render.WidthPoints, render.HeightPoints);
                    page.Thumbnail = await BitmapFactory.CreateAsync(render.EncodedPng);
                }
                else if (page.ImagePath is string imagePath)
                {
                    ThumbnailResult result = await Task.Run(
                        () => _thumbnailService.CreateThumbnail(imagePath, RenderSize, page.ImageEdit, token), token);
                    page.Thumbnail = await BitmapFactory.CreateAsync(result.EncodedPng);
                }
            }
            finally
            {
                _renderGate.Release();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            // File moved or unreadable since it was added; keep the existing thumbnail or blank page,
            // export reports the real error.
            page.RenderFailed = true;
        }
    }

    public void ReleaseThumbnailRequest(PreviewPageViewModel page) => page.IsRealized = false;

    public void Dispose()
    {
        _owner.PropertyChanged -= OnOwnerPropertyChanged;
        Export.PropertyChanged -= OnExportPropertyChanged;

        // Not disposed: pending renders may still observe the token after the dialog closes.
        _cts.Cancel();
    }

    private void OnOwnerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainViewModel.IsLoadingThumbnails)) return;

        OnPropertiesChanged(nameof(IsLoading), nameof(IsReady));

        // Files can also arrive from the phone while the dialog is open; rebuild once they are read.
        if (!IsLoading) RebuildPages();
    }

    private void OnExportPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ExportViewModel.PageMode)) ApplyPageMode();
    }

    private void RebuildPages()
    {
        var pages = new List<PreviewPageViewModel>();
        foreach (ImageItemViewModel item in _owner.Items)
        {
            if (!item.IsPdf)
            {
                pages.Add(PreviewPageViewModel.ForImage(item, pages.Count + 1));
                continue;
            }

            foreach (int pdfPageIndex in item.SelectedPdfPages)
            {
                pages.Add(PreviewPageViewModel.ForPdfPage(item, pdfPageIndex, pages.Count + 1));
            }
        }

        Pages = pages;
        ApplyPageMode();
    }

    private void ApplyPageMode()
    {
        int? maxWidth = Export.ToOptions().MaxWidth;
        foreach (PreviewPageViewModel page in Pages) page.SetPageMode(Export.PageMode, maxWidth);

        // Pages rendered from source PDFs later are not counted; their size is rarely wider than A4 landscape.
        double widest = Pages.Count > 0 ? Pages.Max(p => p.PageWidthPoints) : 0;
        double scale = widest > 0 ? Math.Min(BaseDisplayScale, MaxDisplayWidth / widest) : BaseDisplayScale;
        foreach (PreviewPageViewModel page in Pages) page.SetDisplayScale(scale);
    }
}
