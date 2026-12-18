using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using ImageMerger.Helpers;
using ImageMerger.Models;
using ImageMerger.Services;
using ImageMerger.Services.Compression;
using ImageMerger.Services.Diagnostics;
using ImageMerger.Services.Export;
using Microsoft.UI.Xaml.Controls;

namespace ImageMerger.ViewModels;

/// <summary>
/// Manages PDF export settings, size estimation, and export execution.
/// Supports Auto mode (solver picks the sharpest compression step within the limit)
/// and Manual mode (explicit preset/quality/max-width with over-limit warnings).
/// </summary>
public sealed partial class ExportViewModel : BindableBase
{
    public const int MinMaxWidth = 64;
    public const int MaxMaxWidth = 20000;

    public const string FileExtension = ".pdf";

    private static readonly double[] LimitPresetsMb = [5, 10, 15, 20];
    private const int DefaultLimitIndex = 3; // 20 MB
    private const int CustomLimitIndex = 4;
    private const double MaxCustomLimitMb = 1000; // matches the NumberBox Maximum in MainPage.xaml

    // Max retries using lighter compression steps if actual exported size exceeds the limit.
    private const int MaxExportRetries = 3;

    private const int MaxSaveFolders = 5;

    private readonly IFilePickerService _filePickerService;
    private readonly PdfExporter _pdfExporter;
    private readonly ISizeEstimator _sizeEstimator;
    private readonly TargetSizeSolver _solver;
    private readonly Func<IReadOnlyList<ImageSourceInfo>> _getSources;
    private readonly SettingsService _settings;
    private readonly ReportClient _reportClient;

    private static readonly TimeSpan EstimateDebounce = TimeSpan.FromMilliseconds(300);

    private int _limitIndex = DefaultLimitIndex;
    private double _customLimitMb = LimitPresetsMb[DefaultLimitIndex];
    private bool _isAutoMode = true;
    private bool _isAdvancedExpanded;
    private bool _isPageModeExpanded;

    private CompressionPreset _preset = CompressionPreset.Balanced;
    private PageMode _pageMode = PageMode.UniformWidth;
    private double _customQuality = 85;
    private double _customMaxWidth = 2048;

    private int _itemCount;
    private int _pageCount;
    private bool _hasPageRangeErrors;
    private string _fileName = "";
    private string _defaultFileName = FallbackFileName();
    private SaveFolderOption _selectedSaveFolder;

    private SizeEstimate? _estimate;
    private TargetSizeResult? _autoResult;
    private bool _isEstimating;
    private bool _estimateFailed;

    // Inputs behind the current _estimate, so a pure reorder (which emits Remove + Insert) reuses it.
    private EstimateKey? _estimateKey;

    private CancellationTokenSource? _estimateCts;
    private bool _isEstimatePaused;
    private bool _hasPendingEstimate;

    private bool _isExporting;
    private double _progress;
    private string _progressText = "";
    private CancellationTokenSource? _exportCts;

    private bool _hasResult;
    private InfoBarSeverity _resultSeverity;
    private string _resultTitle = "";
    private string _resultMessage = "";
    private string? _resultPath;
    private string? _errorLogPath;

    private bool _isDone;
    private long _doneBytes;
    private QualityGrade _doneGrade;

    public ExportViewModel(
        IFilePickerService filePickerService,
        PdfExporter pdfExporter,
        ISizeEstimator sizeEstimator,
        Func<IReadOnlyList<ImageSourceInfo>> getSources,
        SettingsService settings,
        ReportClient reportClient)
    {
        _filePickerService = filePickerService;
        _pdfExporter = pdfExporter;
        _sizeEstimator = sizeEstimator;
        _solver = new TargetSizeSolver(sizeEstimator);
        _getSources = getSources;
        _settings = settings;
        _reportClient = reportClient;
        RestoreLimit();
        SaveFolders = new ObservableCollection<SaveFolderOption>(LoadSaveFolders());
        _selectedSaveFolder = SaveFolders[0];

        LimitChoices = (ChoiceViewModel[])
        [
            .. LimitPresetsMb.Select((mb, i) => new ChoiceViewModel(i, FileSizeFormatter.FormatMegabytes(mb), OnLimitChosen)),
            new ChoiceViewModel(CustomLimitIndex, Localizer.Get("Export_LimitOther"), OnLimitChosen),
        ];
        LimitChoices[_limitIndex].SetSelected(true);

        // Order matches CompressionPreset enum values.
        PresetChoices = (ChoiceViewModel[])
        [
            new ChoiceViewModel((int)CompressionPreset.Original, Localizer.Get("Export_PresetOriginal"), OnPresetChosen),
            new ChoiceViewModel((int)CompressionPreset.Balanced, Localizer.Get("Export_PresetBalanced"), OnPresetChosen),
            new ChoiceViewModel((int)CompressionPreset.Compact, Localizer.Get("Export_PresetCompact"), OnPresetChosen),
            new ChoiceViewModel((int)CompressionPreset.Custom, Localizer.Get("Export_PresetCustom"), OnPresetChosen),
        ];

        // Order matches PageMode enum values.
        PageModeChoices = (ChoiceViewModel[])
        [
            new ChoiceViewModel((int)PageMode.UniformWidth, Localizer.Get("Export_PageModeFit"), OnPageModeChosen),
            new ChoiceViewModel((int)PageMode.A4, Localizer.Get("Export_PageModeA4"), OnPageModeChosen),
            new ChoiceViewModel((int)PageMode.Original, Localizer.Get("Export_PageModeOriginal"), OnPageModeChosen),
        ];
        PageModeChoices[(int)_pageMode].SetSelected(true);

        ExportCommand = new AsyncRelayCommand(ExportAsync, () => CanExport);
        CancelCommand = new RelayCommand(() => _exportCts?.Cancel(), () => IsExporting);
        OpenResultCommand = new RelayCommand(OpenResult, () => _resultPath is not null);
        OpenFolderCommand = new RelayCommand(OpenFolder, () => _resultPath is not null);
        DismissDoneCommand = new RelayCommand(() => SetDone(false));
        ChooseSaveFolderCommand = new AsyncRelayCommand(ChooseSaveFolderAsync, () => !IsExporting);
        ReturnToAutoCommand = new RelayCommand(() => IsAutoMode = true, () => !IsAutoMode);
        ChooseNextLimitCommand = new RelayCommand(
            () => { if (NextLimitIndex >= 0) OnLimitChosen(LimitChoices[NextLimitIndex]); },
            () => NextLimitIndex >= 0);
    }

    public IReadOnlyList<ChoiceViewModel> LimitChoices { get; }

    public bool IsCustomLimit => _limitIndex == CustomLimitIndex;

    public double CustomLimitMb
    {
        get => _customLimitMb;
        set
        {
            if (double.IsNaN(value)) return;
            var rounded = Math.Max(1, Math.Round(value, MidpointRounding.AwayFromZero));
            if (SetProperty(ref _customLimitMb, rounded))
            {
                if (IsCustomLimit)
                {
                    SaveLimit();
                    OnInputsChanged();
                }
            }
            else if (rounded != value)
            {
                // Typed "14.6" while already at 15: no change, but the box must still drop the fraction.
                OnPropertyChanged();
            }
        }
    }

    public double LimitMb => IsCustomLimit ? _customLimitMb : LimitPresetsMb[_limitIndex];

    public double LimitBytes => LimitMb * FileSizeFormatter.BytesPerMegabyte;

    private string LimitText => FileSizeFormatter.FormatMegabytes(LimitMb);

    private void OnLimitChosen(ChoiceViewModel choice)
    {
        if (choice.Index == CustomLimitIndex && _limitIndex != CustomLimitIndex)
        {
            _customLimitMb = InitialCustomLimitMb();
            OnPropertyChanged(nameof(CustomLimitMb));
        }

        _limitIndex = choice.Index;
        foreach (ChoiceViewModel c in LimitChoices) c.SetSelected(c == choice);
        OnPropertyChanged(nameof(IsCustomLimit));
        SaveLimit();
        OnInputsChanged();
    }

    private void RestoreLimit()
    {
        if (_settings.LimitMb is not double saved) return;

        int preset = Array.IndexOf(LimitPresetsMb, saved);
        if (preset >= 0)
        {
            _limitIndex = preset;
        }
        else
        {
            _limitIndex = CustomLimitIndex;
            _customLimitMb = Math.Clamp(Math.Round(saved), 1, MaxCustomLimitMb);
        }
    }

    private void SaveLimit() => _settings.LimitMb = LimitMb;

    // Over the limit: start just above the current size so choosing "Khác…" clears the warning at once.
    // Otherwise keep the active limit. Auto mode uses the max-compression estimate, the smallest it can reach.
    private double InitialCustomLimitMb()
    {
        if (!IsOverLimit) return LimitMb;

        long? bytes = _isDone ? _doneBytes
            : IsAutoMode ? _autoResult?.Estimate.Bytes
            : _estimate?.Bytes;
        if (bytes is not long b) return LimitMb;

        return Math.Clamp(Math.Ceiling(b / (double)FileSizeFormatter.BytesPerMegabyte), 1, MaxCustomLimitMb);
    }

    public string MeterCaption => _isDone ? Localizer.Get("Export_MeterActual") : Localizer.Get("Export_MeterEstimated");

    public string MeterValueText =>
        _itemCount == 0 ? "0 MB"
        : _isDone ? FileSizeFormatter.Format(_doneBytes)
        : _estimate is null ? "≈ — MB"
        : $"≈ {FileSizeFormatter.Format(_estimate.Bytes)}";

    public string MeterLimitText => $"/ {LimitText}";

    public double MeterBytes => _isDone ? _doneBytes : _estimate?.Bytes ?? 0;

    public string MeterPillText =>
        _itemCount == 0 ? ""
        : !_isDone && IsEstimating ? Localizer.Get("Export_PillEstimating")
        : IsOverLimit ? Localizer.Get("Export_PillOverLimit")
        : !_isDone && _estimate is null ? Localizer.Get("Export_PillNotEstimated")
        : GradeText(_isDone ? _doneGrade : CurrentGrade);

    public bool IsMeterMuted => _itemCount > 0 && !_isDone && (IsEstimating || _estimate is null);

    public string ExportButtonText => Localizer.Get(IsOverLimit ? "Export_ExportAnyway" : "Export_ExportPdf");

    public bool IsOverLimit =>
        _itemCount > 0 && (_isDone ? _doneBytes > LimitBytes
            : IsAutoMode ? _autoResult is { Fits: false }
            : _estimate is not null && _estimate.Bytes > LimitBytes);

    public StatusTone StatusTone => ComputeStatus().Tone;

    public string StatusTitle => ComputeStatus().Title;

    public string StatusDetail => ComputeStatus().Detail;

    public bool HasStatus => StatusTone != StatusTone.None;

    public bool HasStatusDetail => StatusDetail.Length > 0;

    public bool IsStatusOk => StatusTone == StatusTone.Ok;

    public bool IsStatusBusy => StatusTone == StatusTone.Busy;

    public bool IsStatusInfo => StatusTone == StatusTone.Info;

    public bool IsStatusWarning => StatusTone == StatusTone.Warning;

    private (StatusTone Tone, string Title, string Detail) ComputeStatus()
    {
        if (_itemCount == 0) return (StatusTone.None, "", "");

        if (_isDone)
        {
            return (StatusTone.Ok, Localizer.Get("Export_StatusFileWithin"), "");
        }

        if (HasValidationError) return (StatusTone.Warning, Localizer.Get("Export_StatusInvalidWidth"), ValidationMessage);
        if (_hasPageRangeErrors) return (StatusTone.Warning, Localizer.Get("Export_StatusPageRangeError"), Localizer.Get("Export_StatusPageRangeErrorDetail"));
        if (IsEstimating) return (StatusTone.Busy, Localizer.Get("Export_StatusEstimating"), "");
        if (_estimateFailed || _estimate is null)
        {
            return (StatusTone.Info, Localizer.Get("Export_StatusEstimateFailed"), Localizer.Get("Export_StatusEstimateFailedDetail"));
        }
        if (IsCannotFit) return (StatusTone.None, "", ""); // handled by the dedicated cannot-fit banner

        if (IsOverLimit)
        {
            return (StatusTone.Warning, Localizer.Format("Export_StatusOverLimit", LimitText), Localizer.Get("Export_StatusOverLimitDetail"));
        }

        return (StatusTone.Ok, Localizer.Get("Export_StatusWithin"), "");
    }

    public bool IsCannotFit => _itemCount > 0 && !_isDone && IsAutoMode && !IsEstimating && _autoResult is { Fits: false };

    public string CannotFitTitle => Localizer.Plural("Export_CannotFitTitle", _pageCount, LimitText);

    public string CannotFitMessage =>
        Localizer.Format("Export_CannotFitMessage", FileSizeFormatter.Format(_autoResult?.Estimate.Bytes ?? 0));

    private int NextLimitIndex => Array.FindIndex(LimitPresetsMb, mb => mb > LimitMb);

    public bool HasNextLimit => NextLimitIndex >= 0;

    public string NextLimitText =>
        NextLimitIndex >= 0 ? Localizer.Format("Export_ChooseNextLimit", FileSizeFormatter.FormatMegabytes(LimitPresetsMb[NextLimitIndex])) : "";

    public RelayCommand ChooseNextLimitCommand { get; }

    public IReadOnlyList<ChoiceViewModel> PageModeChoices { get; }

    public PageMode PageMode => _pageMode;

    public string PageModeHint => _pageMode switch
    {
        PageMode.A4 => Localizer.Get("Export_PageModeA4Hint"),
        PageMode.Original => Localizer.Get("Export_PageModeOriginalHint"),
        _ => Localizer.Get("Export_PageModeFitHint"),
    };

    public string PageModeHeaderText => PageModeChoices[(int)_pageMode].Label;

    public bool IsPageModeExpanded
    {
        get => _isPageModeExpanded;
        set => SetProperty(ref _isPageModeExpanded, value);
    }

    private void OnPageModeChosen(ChoiceViewModel choice)
    {
        _pageMode = (PageMode)choice.Index;
        foreach (ChoiceViewModel c in PageModeChoices) c.SetSelected(c == choice);
        OnPropertiesChanged(nameof(PageMode), nameof(PageModeHint), nameof(PageModeHeaderText));

        // A finished export no longer matches the chosen layout; file size is unaffected, so no re-estimate.
        SetDone(false);
    }

    public bool IsAdvancedExpanded
    {
        get => _isAdvancedExpanded;
        set => SetProperty(ref _isAdvancedExpanded, value);
    }

    public bool IsAutoMode
    {
        get => _isAutoMode;
        private set
        {
            if (!SetProperty(ref _isAutoMode, value)) return;

            // No preset chip is selected in auto mode; clicking any preset switches to manual.
            foreach (ChoiceViewModel c in PresetChoices) c.SetSelected(!value && c.Index == (int)_preset);
            OnPropertiesChanged(nameof(IsManualMode), nameof(AdvancedHintText), nameof(IsCustom),
                nameof(ValidationMessage), nameof(HasValidationError), nameof(IsValid));
            ReturnToAutoCommand.NotifyCanExecuteChanged();
            OnInputsChanged();
        }
    }

    public bool IsManualMode => !IsAutoMode;

    public string AdvancedHintText => IsAutoMode ? Localizer.Get("Export_AutoModeHint") : Localizer.Get("Export_ManualModeHint");

    public RelayCommand ReturnToAutoCommand { get; }

    public IReadOnlyList<ChoiceViewModel> PresetChoices { get; }

    public bool IsCustom => !IsAutoMode && _preset == CompressionPreset.Custom;

    private void OnPresetChosen(ChoiceViewModel choice)
    {
        var preset = (CompressionPreset)choice.Index;

        // Seed Custom controls from the currently active settings.
        if (preset == CompressionPreset.Custom && !IsCustom)
        {
            ExportOptions current = ToOptions();
            _customQuality = current.Quality;
            _customMaxWidth = current.MaxWidth ?? WidestImageWidth();
            OnPropertiesChanged(nameof(CustomQuality), nameof(CustomMaxWidth));
        }

        _preset = preset;
        foreach (ChoiceViewModel c in PresetChoices) c.SetSelected(c == choice);
        OnPropertiesChanged(nameof(IsCustom), nameof(ValidationMessage), nameof(HasValidationError), nameof(IsValid));

        if (IsAutoMode) IsAutoMode = false; // setter invokes OnInputsChanged
        else OnInputsChanged();
    }

    // A concrete number tells the user what "keep original" means, so they know how far to reduce.
    // PDF items report width 0: the widths of their embedded images are only known to the estimator.
    private double WidestImageWidth()
    {
        int widest = _getSources().Select(s => s.PixelWidth).DefaultIfEmpty(0).Max();
        return widest > 0 ? Math.Clamp(widest, MinMaxWidth, MaxMaxWidth) : double.NaN;
    }

    public double CustomQuality
    {
        get => _customQuality;
        set
        {
            if (SetProperty(ref _customQuality, value) && IsCustom) OnInputsChanged();
        }
    }

    // Empty NumberBox yields NaN, meaning keep original width.
    public double CustomMaxWidth
    {
        get => _customMaxWidth;
        set
        {
            if (!SetProperty(ref _customMaxWidth, value)) return;
            OnPropertiesChanged(nameof(ValidationMessage), nameof(HasValidationError), nameof(IsValid));
            if (IsCustom) OnInputsChanged();
        }
    }

    public string ValidationMessage =>
        IsCustom && !double.IsNaN(CustomMaxWidth) && CustomMaxWidth is < MinMaxWidth or > MaxMaxWidth
            ? Localizer.Format("Export_MaxWidthRange", MinMaxWidth, MaxMaxWidth.ToString("N0", CultureInfo.CurrentCulture))
            : "";

    public bool HasValidationError => ValidationMessage.Length > 0;

    public bool IsValid => !HasValidationError;

    public string FileName
    {
        get => _fileName;
        set
        {
            if (SetProperty(ref _fileName, value))
            {
                OnPropertiesChanged(nameof(FileNameError), nameof(HasFileNameError));
                RaiseExportStateChanged();
            }
        }
    }

    public string DefaultFileName
    {
        get => _defaultFileName;
        private set => SetProperty(ref _defaultFileName, value);
    }

    public string ResolvedFileName
    {
        get
        {
            string name = FileName.Trim();
            if (name.EndsWith(FileExtension, StringComparison.OrdinalIgnoreCase))
            {
                name = name[..^FileExtension.Length].TrimEnd();
            }
            return name.Length > 0 ? name : DefaultFileName;
        }
    }

    public string FileNameError =>
        ResolvedFileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            ? Localizer.Get("Export_FileNameInvalidChars")
            : "";

    public bool HasFileNameError => FileNameError.Length > 0;

    public ObservableCollection<SaveFolderOption> SaveFolders { get; }

    public SaveFolderOption SelectedSaveFolder
    {
        get => _selectedSaveFolder;
        set
        {
            // ComboBox pushes null while its items change.
            if (value is not null) SetProperty(ref _selectedSaveFolder, value);
        }
    }

    public AsyncRelayCommand ChooseSaveFolderCommand { get; }

    // Missing folders (unplugged USB, deleted) stay in settings but are hidden until they come back.
    private IEnumerable<SaveFolderOption> LoadSaveFolders()
    {
        List<SaveFolderOption> folders = _settings.SaveFolders
            .Where(Directory.Exists)
            .Take(MaxSaveFolders)
            .Select(path => new SaveFolderOption(path))
            .ToList();
        return folders.Count > 0 ? folders : [new SaveFolderOption(SaveFolderOption.DownloadsPath)];
    }

    private async Task ChooseSaveFolderAsync()
    {
        string? path;
        try
        {
            path = await _filePickerService.PickFolderAsync(SelectedSaveFolder.Path);
        }
        catch (Exception)
        {
            ShowResult(InfoBarSeverity.Error, Localizer.Get("Export_FolderPickerFailed"), Localizer.Get("Export_FolderPickerFailedDetail"), null);
            return;
        }
        if (path is null) return;

        SaveFolderOption? option = SaveFolders.FirstOrDefault(f => f.Matches(path));
        if (option is null)
        {
            option = new SaveFolderOption(path);
            SaveFolders.Insert(0, option);
            if (SaveFolders.Count > MaxSaveFolders) SaveFolders.RemoveAt(SaveFolders.Count - 1);
        }
        SelectedSaveFolder = option;
        RememberSaveFolder(option);
    }

    public void RemoveSaveFolder(SaveFolderOption folder)
    {
        _settings.SaveFolders = _settings.SaveFolders.Where(p => !folder.Matches(p)).ToArray();

        // Selection moves first so the bound list never points at a removed item.
        if (SaveFolders.Count == 1) SaveFolders.Add(new SaveFolderOption(SaveFolderOption.DownloadsPath));
        if (SelectedSaveFolder == folder) SelectedSaveFolder = SaveFolders.First(f => f != folder);
        SaveFolders.Remove(folder);
    }

    // Only the stored order changes; reordering the bound list would reset the selection.
    private void RememberSaveFolder(SaveFolderOption folder)
    {
        _settings.SaveFolders = (string[])
        [
            folder.Path,
            .. _settings.SaveFolders.Where(p => !folder.Matches(p)).Take(MaxSaveFolders - 1),
        ];
    }

    // Never overwrite: an existing name gets " (2)", " (3)"... like Explorer does.
    private static string UniqueOutputPath(string folder, string name)
    {
        string path = Path.Combine(folder, name + FileExtension);
        for (int n = 2; File.Exists(path); n++)
        {
            path = Path.Combine(folder, $"{name} ({n}){FileExtension}");
        }
        return path;
    }

    // Over-limit only warns, never blocks: the estimate has ±20% error and the portal may accept more than the chosen limit.
    // Auto mode still waits for estimation so it exports at the solved step.
    private bool CanExport =>
        _itemCount > 0 && IsValid && !_hasPageRangeErrors && !HasFileNameError && !IsExporting
        && !(IsAutoMode && IsEstimating);

    public string ExportBlockedText =>
        _itemCount == 0 ? Localizer.Get("Export_BlockedNoPages")
        : _hasPageRangeErrors ? Localizer.Get("Export_BlockedPageRange")
        : HasValidationError ? Localizer.Get("Export_BlockedMaxWidth")
        : "";

    public bool HasExportBlockedText => ExportBlockedText.Length > 0;

    public AsyncRelayCommand ExportCommand { get; }

    public bool IsExporting
    {
        get => _isExporting;
        private set
        {
            if (SetProperty(ref _isExporting, value))
            {
                OnPropertiesChanged(nameof(IsNotExporting), nameof(IsFooterIdle));
                CancelCommand.NotifyCanExecuteChanged();
                ChooseSaveFolderCommand.NotifyCanExecuteChanged();
                RaiseExportStateChanged();
            }
        }
    }

    public bool IsNotExporting => !IsExporting;

    public double Progress
    {
        get => _progress;
        private set
        {
            if (SetProperty(ref _progress, value)) OnPropertyChanged(nameof(ProgressPercentText));
        }
    }

    public string ProgressPercentText => $"{Progress:0}%";

    public string ProgressText
    {
        get => _progressText;
        private set => SetProperty(ref _progressText, value);
    }

    public RelayCommand CancelCommand { get; }

    public bool IsFooterIdle => !IsExporting && !_isDone;

    public bool IsDone => _isDone;

    public string ResultFileName => _resultPath is null ? "" : Path.GetFileName(_resultPath);

    public string ResultFolderText => _resultPath is null ? "" : Localizer.Format("Export_SavedIn", Path.GetDirectoryName(_resultPath));

    public bool HasResult
    {
        get => _hasResult;
        set => SetProperty(ref _hasResult, value);
    }

    public InfoBarSeverity ResultSeverity
    {
        get => _resultSeverity;
        private set => SetProperty(ref _resultSeverity, value);
    }

    public string ResultTitle
    {
        get => _resultTitle;
        private set => SetProperty(ref _resultTitle, value);
    }

    public string ResultMessage
    {
        get => _resultMessage;
        private set => SetProperty(ref _resultMessage, value);
    }

    public bool CanOpenResult => _resultPath is not null;

    public RelayCommand OpenResultCommand { get; }

    public RelayCommand OpenFolderCommand { get; }

    public RelayCommand DismissDoneCommand { get; }

    /// <summary>
    /// Updates item count and default filename. Only changes <see cref="DefaultFileName"/> when
    /// transitioning from empty to non-empty so reordering doesn't churn the suggested name.
    /// </summary>
    public void SetItems(int count, string? firstItemPath)
    {
        bool wasEmpty = _itemCount == 0;
        _itemCount = count;

        if (count == 0)
        {
            FileName = "";
            DefaultFileName = FallbackFileName();
        }
        else if (wasEmpty && firstItemPath is not null)
        {
            string name = Path.GetFileNameWithoutExtension(firstItemPath);
            DefaultFileName = name.Length > 0 ? name : FallbackFileName();
        }

        OnPropertiesChanged(nameof(FileNameError), nameof(HasFileNameError));
        OnInputsChanged();
    }

    public void SetPageCount(int pageCount)
    {
        _pageCount = pageCount;
        OnPropertyChanged(nameof(CannotFitTitle));
    }

    public void SetPageRangeErrors(bool hasErrors)
    {
        _hasPageRangeErrors = hasErrors;
        OnInputsChanged();
    }

    /// <summary>An item's pixels changed (rotated or cropped) without the list itself changing.</summary>
    public void NotifySourcesChanged() => OnInputsChanged();

    public void PauseEstimates() => _isEstimatePaused = true;

    public void ResumeEstimates()
    {
        _isEstimatePaused = false;
        if (!_hasPendingEstimate) return;

        _hasPendingEstimate = false;
        RequestEstimate();
    }

    public bool IsEstimating
    {
        get => _isEstimating;
        private set => SetProperty(ref _isEstimating, value);
    }

    private void OnInputsChanged()
    {
        SetDone(false);
        RequestEstimate();
    }

    private void RequestEstimate()
    {
        // Do not dispose the previous CTS here; its running task may still read the token and disposes it in finally.
        _estimateCts?.Cancel();

        if (_isEstimatePaused)
        {
            _hasPendingEstimate = true;
            return;
        }

        if (_itemCount == 0 || !IsValid || _hasPageRangeErrors)
        {
            _estimateCts = null;
            IsEstimating = false;
            _estimate = null;
            _estimateKey = null;
            _autoResult = null;
            _estimateFailed = false;
            RaiseDisplayChanged();
            return;
        }

        if (_estimateKey is not null && _estimateKey == CreateEstimateKey(_getSources()))
        {
            _estimateCts = null;
            IsEstimating = false;
            RaiseDisplayChanged();
            return;
        }

        var cts = new CancellationTokenSource();
        _estimateCts = cts;
        IsEstimating = true;
        RaiseDisplayChanged();

        _ = RunEstimateAsync(cts);
    }

    private async Task RunEstimateAsync(CancellationTokenSource cts)
    {
        CancellationToken token = cts.Token;
        try
        {
            await Task.Delay(EstimateDebounce, token);

            IReadOnlyList<ImageSourceInfo> sources = _getSources();
            EstimateKey key = CreateEstimateKey(sources);

            if (IsAutoMode)
            {
                TargetSizeResult result = await _solver.SolveAsync(sources, (long)LimitBytes, 0, token);
                token.ThrowIfCancellationRequested();
                _autoResult = result;
                _estimate = result.Estimate;
            }
            else
            {
                SizeEstimate estimate = await _sizeEstimator.EstimateAsync(sources, ToOptions(), token);
                token.ThrowIfCancellationRequested();
                _autoResult = null;
                _estimate = estimate;
            }
            _estimateKey = key;
            _estimateFailed = false;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            // Never block export if estimation fails; post-export size check acts as fallback.
            Debug.WriteLine($"[SizeEstimate] Failed: {ex}");
            _estimate = null;
            _estimateKey = null;
            _autoResult = null;
            _estimateFailed = true;
        }
        finally
        {
            if (_estimateCts == cts)
            {
                _estimateCts = null;
                IsEstimating = false;
            }
            cts.Dispose();
            RaiseDisplayChanged();
        }
    }

    private async Task ExportAsync()
    {
        bool isAuto = IsAutoMode;
        int stepIndex = _autoResult?.StepIndex ?? 0;
        // Page mode is kept out of ToOptions() so changing it never triggers a re-estimate.
        PageMode pageMode = _pageMode;
        ExportOptions options = ToOptions() with { PageMode = pageMode };
        long limitBytes = (long)LimitBytes;
        QualityGrade grade = CurrentGrade;
        SizeEstimate? estimate = IsEstimating ? null : _estimate;

        SaveFolderOption folder = SelectedSaveFolder;
        if (!Directory.Exists(folder.Path))
        {
            ShowResult(
                InfoBarSeverity.Error,
                Localizer.Format("Export_FolderMissing", folder.Name),
                Localizer.Get("Export_FolderMissingDetail"),
                null);
            return;
        }
        string outputPath = UniqueOutputPath(folder.Path, ResolvedFileName);

        IReadOnlyList<ImageSourceInfo> sources = _getSources();
        var progress = new Progress<double>(value => Progress = value * 100);

        _exportCts = new CancellationTokenSource();
        Progress = 0;
        ProgressText = Localizer.Get("Export_ProgressCreating");
        HasResult = false;
        IsExporting = true;
        try
        {
            int pageCount = await _pdfExporter.ExportAsync(sources, outputPath, options, progress, _exportCts.Token);
            long size = new FileInfo(outputPath).Length;
            RememberSaveFolder(folder);
            if (estimate is not null) LogEstimateAccuracy(options, pageCount, estimate, size);

            // In auto mode, retry with lighter ladder steps if actual output exceeds the limit.
            int lastStep = CompressionLadder.Steps.Count - 1;
            for (int retry = 0; isAuto && size > limitBytes && stepIndex < lastStep && retry < MaxExportRetries; retry++)
            {
                stepIndex++;
                CompressionStep step = CompressionLadder.Steps[stepIndex];
                options = step.ToOptions() with { PageMode = pageMode };
                grade = step.Grade;
                Progress = 0;
                ProgressText = Localizer.Get("Export_ProgressRetrying");
                pageCount = await _pdfExporter.ExportAsync(sources, outputPath, options, progress, _exportCts.Token);
                size = new FileInfo(outputPath).Length;
            }

            if (size <= limitBytes)
            {
                ShowDone(outputPath, size, grade);
            }
            else
            {
                ShowResult(
                    InfoBarSeverity.Warning,
                    Localizer.Format("Export_SavedOverLimit", Path.GetFileName(outputPath)),
                    Localizer.Format("Export_SavedOverLimitDetail", FileSizeFormatter.Format(size), FileSizeFormatter.Format(limitBytes)),
                    outputPath);
            }
        }
        catch (OperationCanceledException)
        {
            ShowResult(InfoBarSeverity.Informational, Localizer.Get("Export_Cancelled"), "", null);
        }
        catch (SourceReadException ex)
        {
            // A damaged or password-protected input is the user's file, not an app bug: no error log.
            string name = Path.GetFileName(ex.SourcePath);
            ShowResult(
                InfoBarSeverity.Error,
                Localizer.Get("Export_Failed"),
                Localizer.Format(ex.IsPdf ? "Export_SourceReadPdf" : "Export_SourceReadImage", name),
                null);
        }
        catch (UnauthorizedAccessException)
        {
            // Read-only folder or Controlled folder access: the user's setup, not an app bug.
            ShowResult(
                InfoBarSeverity.Error,
                Localizer.Format("Export_FolderNoAccess", folder.Name),
                Localizer.Get("Export_FolderNoAccessDetail"),
                null);
        }
        catch (Exception ex)
        {
            string? logPath = ErrorLog.Write(ex, "Export PDF", isFatal: false);
            ShowResult(InfoBarSeverity.Error, Localizer.Get("Export_Failed"), ex.Message, null);
            SetErrorLogPath(logPath);
        }
        finally
        {
            _exportCts.Dispose();
            _exportCts = null;
            IsExporting = false;
        }
    }

    private void ShowDone(string path, long size, QualityGrade grade)
    {
        SetResultPath(path);
        _doneBytes = size;
        _doneGrade = grade;
        SetDone(true);
    }

    private void SetDone(bool isDone)
    {
        if (_isDone == isDone) return;
        _isDone = isDone;
        OnPropertiesChanged(nameof(IsDone), nameof(IsFooterIdle));
        RaiseDisplayChanged();
    }

    private void ShowResult(InfoBarSeverity severity, string title, string message, string? path)
    {
        SetErrorLogPath(null);
        ResultSeverity = severity;
        ResultTitle = title;
        ResultMessage = message;
        SetResultPath(path);
        HasResult = true;
    }

    /// <summary>Offered only for unexpected export failures; known causes (bad input, no access) have no log.</summary>
    public bool CanReportError => _errorLogPath is not null;

    /// <summary>Null when the log is gone (rotated out or unreadable), so there is nothing to send.</summary>
    public ErrorReportViewModel? CreateErrorReport()
    {
        if (_errorLogPath is null) return null;

        string log = ErrorLogFiles.ReadAll((string[])[_errorLogPath]);
        if (log.Length == 0)
        {
            SetErrorLogPath(null);
            return null;
        }
        return new ErrorReportViewModel(_reportClient, log);
    }

    /// <summary>Hides the button once the user chose Send, so the same failure is not reported twice.</summary>
    public void OnErrorReportClosed(ErrorReportViewModel report)
    {
        if (report.IsSendRequested) SetErrorLogPath(null);
    }

    private void SetErrorLogPath(string? path)
    {
        _errorLogPath = path;
        OnPropertyChanged(nameof(CanReportError));
    }

    private void SetResultPath(string? path)
    {
        _resultPath = path;
        OnPropertiesChanged(nameof(CanOpenResult), nameof(ResultFileName), nameof(ResultFolderText));
        OpenResultCommand.NotifyCanExecuteChanged();
        OpenFolderCommand.NotifyCanExecuteChanged();
    }

    private void OpenResult()
    {
        if (_resultPath is null) return;
        try
        {
            Process.Start(new ProcessStartInfo(_resultPath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowResult(InfoBarSeverity.Error, Localizer.Get("Export_OpenFileFailed"), ex.Message, null);
        }
    }

    private void OpenFolder()
    {
        if (_resultPath is null) return;
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{_resultPath}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowResult(InfoBarSeverity.Error, Localizer.Get("Export_OpenFolderFailed"), ex.Message, null);
        }
    }

    // Sources are sorted because page order does not affect the PDF size.
    // Auto mode leaves Options out: there ToOptions() is derived from the estimate itself.
    private EstimateKey CreateEstimateKey(IReadOnlyList<ImageSourceInfo> sources) => new(
        IsAutoMode,
        LimitBytes,
        IsAutoMode ? null : ToOptions(),
        string.Join('\n', sources.Select(s => s.ToString()).Order(StringComparer.Ordinal)));

    private sealed record EstimateKey(bool IsAutoMode, double LimitBytes, ExportOptions? Options, string Sources);

    public ExportOptions ToOptions() =>
        IsAutoMode
            ? (_autoResult?.Step ?? CompressionLadder.Steps[0]).ToOptions()
            : new ExportOptions { Preset = _preset, Quality = CurrentSettings().PdfQuality, MaxWidth = CurrentSettings().MaxWidth };

    private PresetSettings CurrentSettings()
    {
        if (_preset != CompressionPreset.Custom) return PresetSettings.For(_preset);

        int quality = (int)Math.Round(CustomQuality);
        int? maxWidth = double.IsNaN(CustomMaxWidth) ? null : (int)CustomMaxWidth;
        return new PresetSettings(quality, maxWidth);
    }

    private QualityGrade CurrentGrade =>
        IsAutoMode ? _autoResult?.Step.Grade ?? QualityGrade.VerySharp : GradeFor(CurrentSettings());

    // Matches CompressionLadder grade thresholds.
    private static QualityGrade GradeFor(PresetSettings s) =>
        s.PdfQuality >= 85 && s.MaxWidth is null or >= 2560 ? QualityGrade.VerySharp
        : s.PdfQuality >= 75 && s.MaxWidth is null or >= 1600 ? QualityGrade.Sharp
        : QualityGrade.Readable;

    private static string GradeText(QualityGrade grade) => grade switch
    {
        QualityGrade.VerySharp => Localizer.Get("Export_GradeVerySharp"),
        QualityGrade.Sharp => Localizer.Get("Export_GradeSharp"),
        _ => Localizer.Get("Export_GradeReadable"),
    };

    private void RaiseDisplayChanged()
    {
        OnPropertiesChanged(
            nameof(LimitMb), nameof(LimitBytes),
            nameof(MeterCaption), nameof(MeterValueText), nameof(MeterLimitText), nameof(MeterBytes),
            nameof(MeterPillText), nameof(IsMeterMuted), nameof(IsOverLimit), nameof(ExportButtonText),
            nameof(StatusTone), nameof(StatusTitle), nameof(StatusDetail), nameof(HasStatus), nameof(HasStatusDetail),
            nameof(IsStatusOk), nameof(IsStatusBusy), nameof(IsStatusInfo), nameof(IsStatusWarning),
            nameof(IsCannotFit), nameof(CannotFitTitle), nameof(CannotFitMessage),
            nameof(HasNextLimit), nameof(NextLimitText));
        ChooseNextLimitCommand.NotifyCanExecuteChanged();
        RaiseExportStateChanged();
    }

    private void RaiseExportStateChanged()
    {
        OnPropertiesChanged(nameof(ExportBlockedText), nameof(HasExportBlockedText));
        ExportCommand.NotifyCanExecuteChanged();
    }

    private static double PercentError(long estimated, long actual) =>
        actual > 0 ? 100.0 * (estimated - actual) / actual : 0;

    // Debug calibration log: suggested k = -ln(actual / uncorrected) / ln(scale) for SampleSizeEstimator.ScaleExponent.
    private static void LogEstimateAccuracy(ExportOptions options, int pageCount, SizeEstimate estimate, long actual)
    {
        string suggestedK = estimate.TypicalScale > 1.5
            ? (-Math.Log((double)actual / estimate.UncorrectedBytes) / Math.Log(estimate.TypicalScale)).ToString("0.000")
            : "n/a (images close to sample size)";

        Debug.WriteLine(
            $"[SizeEstimate] q={options.Quality} maxWidth={options.MaxWidth?.ToString() ?? "original"} pages={pageCount} " +
            $"estimate={estimate.Bytes} actual={actual} error={PercentError(estimate.Bytes, actual):+0.0;-0.0}% " +
            $"uncorrected={estimate.UncorrectedBytes} scale={estimate.TypicalScale:0.0} suggestedK={suggestedK}");
    }

    private static string FallbackFileName() =>
        Localizer.Format("Export_DefaultFileName", DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
}
