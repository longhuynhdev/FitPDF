using ImageMerger.Helpers;
using ImageMerger.Models;
using ImageMerger.Services;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
// The PageRangeError property below hides the Core type of the same name.
using RangeError = ImageMerger.Helpers.PageRangeError;

namespace ImageMerger.ViewModels;

/// <summary>Item in the page list. Holds only a thumbnail, never the full-resolution image.</summary>
public sealed partial class ImageItemViewModel : BindableBase
{
    private readonly long _fileSizeBytes;
    private readonly string _kindText;
    private int _pageCount = 1;
    private string _firstPageText = "";
    private string _lastPageText = "";
    private string _pageNumberToolTip = "";
    private int _pdfPageCount; // 0 until PDF is loaded (or non-PDF)
    private string _pageRangeText = "";
    private string _pageRangeError = "";
    private IReadOnlyList<int>? _selectedPages; // null = all pages
    private bool _isFirst;
    private bool _isLast;
    private string _sizeText;
    private ImageSource? _thumbnail;
    private bool _isLoading = true;
    private ImageEdit _edit = ImageEdit.None;
    private int _orientedWidth;
    private int _orientedHeight;
    private CancellationTokenSource? _editThumbnailCts;
    private readonly Action<ImageItemViewModel, MoveTarget> _moveCallback;
    private readonly Action<ImageItemViewModel> _removeCallback;
    private readonly Action<ImageItemViewModel> _pagesChangedCallback;
    private readonly Action<ImageItemViewModel> _editedCallback;

    public ImageItemViewModel(
        string path,
        Action<ImageItemViewModel, MoveTarget> moveCallback,
        Action<ImageItemViewModel> removeCallback,
        Action<ImageItemViewModel> pagesChangedCallback,
        Action<ImageItemViewModel> editedCallback,
        bool isFromPhone = false)
    {
        Path = path;
        DisplayName = System.IO.Path.GetFileName(path);
        IsPdf = SupportedFormats.IsPdf(path);
        _kindText = IsPdf ? "PDF" : Localizer.Get(isFromPhone ? "Item_KindPhoneImage" : "Item_KindImage");

        var fileInfo = new FileInfo(path);
        _fileSizeBytes = fileInfo.Length;
        LastWriteTime = fileInfo.LastWriteTime;
        _sizeText = $"{_kindText} · {FileSizeFormatter.Format(_fileSizeBytes)}";

        _moveCallback = moveCallback;
        _removeCallback = removeCallback;
        _pagesChangedCallback = pagesChangedCallback;
        _editedCallback = editedCallback;

        MoveToTopCommand = new RelayCommand(() => _moveCallback(this, MoveTarget.Top), () => !IsFirst);
        MoveUpCommand = new RelayCommand(() => _moveCallback(this, MoveTarget.Up), () => !IsFirst);
        MoveDownCommand = new RelayCommand(() => _moveCallback(this, MoveTarget.Down), () => !IsLast);
        MoveToBottomCommand = new RelayCommand(() => _moveCallback(this, MoveTarget.Bottom), () => !IsLast);
        RemoveCommand = new RelayCommand(() => _removeCallback(this));
        // Blocked while the first load runs: it would finish later and show the unedited thumbnail.
        RotateLeftCommand = new RelayCommand(() => SetEdit(Edit.Rotate(-90)), () => IsEditable && !IsLoading);
        RotateRightCommand = new RelayCommand(() => SetEdit(Edit.Rotate(90)), () => IsEditable && !IsLoading);
    }

    public string Path { get; }

    public string DisplayName { get; }

    public bool IsPdf { get; }

    /// <summary>
    /// Output page count contributed by this item. Retains the last valid count while
    /// <see cref="PageRangeText"/> has an error so page numbers do not jump.
    /// </summary>
    public int PageCount
    {
        get => _pageCount;
        private set => SetProperty(ref _pageCount, value);
    }

    public string PageRangeText
    {
        get => _pageRangeText;
        set
        {
            if (SetProperty(ref _pageRangeText, value)) ApplyPageRange();
        }
    }

    public string PageRangeError
    {
        get => _pageRangeError;
        private set
        {
            if (SetProperty(ref _pageRangeError, value)) OnPropertyChanged(nameof(HasPageRangeError));
        }
    }

    public bool HasPageRangeError => PageRangeError.Length > 0;

    // Disabled until PDF page count is known for validation.
    public bool IsPageRangeEnabled => _pdfPageCount > 0;

    private void ApplyPageRange()
    {
        if (_pdfPageCount == 0) return;

        if (PageRangeParser.TryParse(_pageRangeText, _pdfPageCount, out IReadOnlyList<int>? pages, out RangeError? error))
        {
            _selectedPages = pages;
            PageCount = pages?.Count ?? _pdfPageCount;
        }
        PageRangeError = error is null ? "" : Describe(error);
        UpdatePdfSizeText();
        _pagesChangedCallback(this);
    }

    // The selected count lets users check a long range without reading it back; on a range error
    // it keeps the last valid count, matching the page numbers beside the row.
    private void UpdatePdfSizeText()
    {
        string pages = Localizer.Plural("Item_PdfPages", _pdfPageCount);
        string selected = _selectedPages is null ? "" : $" · {Localizer.Plural("Item_PdfSelectedPages", PageCount)}";
        SizeText = $"{_kindText} {pages}{selected} · {FileSizeFormatter.Format(_fileSizeBytes)}";
    }

    private static string Describe(RangeError error) => error.Kind switch
    {
        PageRangeErrorKind.InvalidPart => Localizer.Format("PageRange_InvalidPart", error.Part),
        PageRangeErrorKind.Reversed => Localizer.Format("PageRange_Reversed", error.Part, error.Last, error.First),
        PageRangeErrorKind.Empty => Localizer.Get("PageRange_Empty"),
        PageRangeErrorKind.PageZero => Localizer.Get("PageRange_PageZero"),
        _ => Localizer.Plural("PageRange_OutOfRange", error.PageCount),
    };

    /// <summary>Returns export/estimation sources in output order; PDFs with no range yield a single whole-file entry.</summary>
    public IEnumerable<ImageSourceInfo> GetSources()
    {
        if (!IsPdf) return (ImageSourceInfo[])[Source ?? new ImageSourceInfo(Path, null, 0, 0, Edit: _edit)];

        int? pdfPageCount = _pdfPageCount > 0 ? _pdfPageCount : null;
        if (_selectedPages is null) return (ImageSourceInfo[])[new ImageSourceInfo(Path, null, 0, 0, pdfPageCount)];
        return _selectedPages.Select(index => new ImageSourceInfo(Path, index, 0, 0, pdfPageCount));
    }

    /// <summary>0-based PDF pages that go into the output; empty until the PDF has loaded (or for images).</summary>
    public IReadOnlyList<int> SelectedPdfPages => _selectedPages ?? (int[])[.. Enumerable.Range(0, _pdfPageCount)];

    /// <summary>
    /// Drops one output page by rewriting <see cref="PageRangeText"/>; the file itself is untouched.
    /// Returns false when it was the last page (or the page count is not known yet): remove the item instead.
    /// </summary>
    /// <param name="position">Position in <see cref="SelectedPdfPages"/>, since a range may list a page twice.</param>
    public bool TryRemovePdfPage(int position)
    {
        IReadOnlyList<int> pages = SelectedPdfPages;
        if (!IsPdf || pages.Count <= 1 || position < 0 || position >= pages.Count) return false;

        PageRangeText = PageRangeParser.Format((int[])[.. pages.Take(position), .. pages.Skip(position + 1)]);
        return true;
    }

    public long FileSizeBytes => _fileSizeBytes;

    public DateTime LastWriteTime { get; }

    public string FirstPageText
    {
        get => _firstPageText;
        private set => SetProperty(ref _firstPageText, value);
    }

    /// <summary>Empty when this item contributes a single page.</summary>
    public string LastPageText
    {
        get => _lastPageText;
        private set
        {
            if (SetProperty(ref _lastPageText, value)) OnPropertyChanged(nameof(HasPageRange));
        }
    }

    public bool HasPageRange => LastPageText.Length > 0;

    public string PageNumberToolTip
    {
        get => _pageNumberToolTip;
        private set => SetProperty(ref _pageNumberToolTip, value);
    }

    public void SetFirstPage(int firstPage)
    {
        int lastPage = firstPage + PageCount - 1;
        // Range is stacked (no dash) so 4-digit numbers fit a narrow column and stay centred.
        FirstPageText = firstPage.ToString();
        LastPageText = PageCount > 1 ? lastPage.ToString() : "";
        PageNumberToolTip = PageCount > 1
            ? Localizer.Format("Item_PageRangeToolTip", firstPage, lastPage)
            : Localizer.Format("Item_PageToolTip", firstPage);
    }

    public bool IsFirst
    {
        get => _isFirst;
        set
        {
            if (SetProperty(ref _isFirst, value))
            {
                MoveToTopCommand.NotifyCanExecuteChanged();
                MoveUpCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool IsLast
    {
        get => _isLast;
        set
        {
            if (SetProperty(ref _isLast, value))
            {
                MoveDownCommand.NotifyCanExecuteChanged();
                MoveToBottomCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public RelayCommand MoveToTopCommand { get; }

    public RelayCommand MoveUpCommand { get; }

    public RelayCommand MoveDownCommand { get; }

    public RelayCommand MoveToBottomCommand { get; }

    public RelayCommand RemoveCommand { get; }

    public RelayCommand RotateLeftCommand { get; }

    public RelayCommand RotateRightCommand { get; }

    /// <summary>Only images can be rotated or cropped; PDF pages are copied as they are.</summary>
    public bool IsEditable => !IsPdf;

    public ImageEdit Edit => _edit;

    public bool IsEdited => !_edit.IsNone;

    public void SetEdit(ImageEdit edit)
    {
        if (!IsEditable || edit == _edit) return;

        _edit = edit;
        UpdateSource();
        OnPropertiesChanged(nameof(Edit), nameof(IsEdited));
        _editedCallback(this);
    }

    private void UpdateSource()
    {
        if (_orientedWidth == 0) return; // not loaded yet; the first load uses the current edit

        (int width, int height) = _edit.Apply(_orientedWidth, _orientedHeight);
        Source = new ImageSourceInfo(Path, null, width, height, Edit: _edit);
    }

    /// <summary>Re-renders the list thumbnail after an edit; a newer edit cancels an older render.</summary>
    public async Task RefreshEditedThumbnailAsync(ThumbnailService thumbnailService)
    {
        _editThumbnailCts?.Cancel();
        var cts = new CancellationTokenSource();
        _editThumbnailCts = cts;
        ImageEdit edit = _edit;

        IsLoading = true;
        try
        {
            ThumbnailResult result = await Task.Run(
                () => thumbnailService.CreateThumbnail(Path, ThumbnailService.DefaultMaxSize, edit, cts.Token),
                cts.Token);
            if (cts.IsCancellationRequested) return;
            Thumbnail = await BitmapFactory.CreateAsync(result.EncodedPng);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is ImageMagick.MagickException or IOException or UnauthorizedAccessException)
        {
            // File changed since it was added; keep the old thumbnail, export reports the real error.
        }
        finally
        {
            if (_editThumbnailCts == cts) IsLoading = false;
        }
    }

    public ImageSourceInfo? Source { get; private set; }

    public string SizeText
    {
        get => _sizeText;
        set => SetProperty(ref _sizeText, value);
    }

    public ImageSource? Thumbnail
    {
        get => _thumbnail;
        set => SetProperty(ref _thumbnail, value);
    }

    public bool IsLoading
    {
        get => _isLoading;
        set
        {
            if (!SetProperty(ref _isLoading, value)) return;
            RotateLeftCommand.NotifyCanExecuteChanged();
            RotateRightCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>
    /// Must be called on the UI thread; decoding runs off-thread while <see cref="BitmapImage"/> is created on UI.
    /// Returns false if the file cannot be read (corrupt, password-protected, inaccessible).
    /// </summary>
    public async Task<bool> LoadThumbnailAsync(
        ThumbnailService thumbnailService,
        PdfThumbnailService pdfThumbnailService,
        CancellationToken cancellationToken)
    {
        try
        {
            if (IsPdf)
            {
                PdfThumbnailResult pdf = await pdfThumbnailService.CreatePdfThumbnailAsync(
                    Path, ThumbnailService.DefaultMaxSize, cancellationToken);
                _pdfPageCount = pdf.PageCount;
                OnPropertyChanged(nameof(IsPageRangeEnabled));
                ApplyPageRange();
                Thumbnail = await BitmapFactory.CreateAsync(pdf.EncodedPng);
                return true;
            }

            ThumbnailResult result = await Task.Run(
                () => thumbnailService.CreateThumbnail(Path, ThumbnailService.DefaultMaxSize, _edit, cancellationToken),
                cancellationToken);

            _orientedWidth = result.PixelWidth;
            _orientedHeight = result.PixelHeight;
            UpdateSource();
            Thumbnail = await BitmapFactory.CreateAsync(result.EncodedPng);
            return true;
        }
        catch (OperationCanceledException)
        {
            return true;
        }
        catch (Exception ex) when (ex is ImageMagick.MagickException or IOException or UnauthorizedAccessException || IsPdf)
        {
            // Windows.Data.Pdf reports password-protected/corrupt PDFs via generic Exception with HResult.
            return false;
        }
        finally
        {
            IsLoading = false;
        }
    }
}
