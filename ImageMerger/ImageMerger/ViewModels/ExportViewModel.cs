using System.Diagnostics;
using ImageMerger.Helpers;
using ImageMerger.Models;
using ImageMerger.Services;
using ImageMerger.Services.Compression;
using ImageMerger.Services.Export;
using Microsoft.UI.Xaml.Controls;

namespace ImageMerger.ViewModels;

/// <summary>
/// Panel xuất PDF bên phải (design/DESIGN_SPEC.md, "Bước 2" và "Bước 3"): giới hạn dung lượng, đồng hồ dung lượng,
/// tuỳ chỉnh nâng cao, tên file, nút Xuất, tiến độ và kết quả.
/// Sống cùng MainViewModel (property <c>Export</c>) nên lựa chọn được giữ suốt phiên làm việc.
///
/// Hai chế độ (BUILD_PLAN.md Phase T):
/// - **Tự động** (mặc định): người dùng chỉ chọn giới hạn, <see cref="TargetSizeSolver"/> chọn bậc nén nét nhất mà vẫn vừa.
/// - **Tự chỉnh**: người dùng chọn preset/slider trong "Tuỳ chỉnh nâng cao". App chỉ cảnh báo khi vượt giới hạn.
///
/// Mọi chữ hiển thị (câu trạng thái, chữ trên đồng hồ) được tính ở đây, View chỉ việc bind.
/// </summary>
public sealed class ExportViewModel : BindableBase
{
    public const int MinMaxWidth = 64;
    public const int MaxMaxWidth = 20000;

    public const string FileExtension = ".pdf";

    /// <summary>Các chip giới hạn có sẵn (MB). Chip cuối "Khác…" cho phép nhập số tuỳ ý (kể cả dưới 5 MB).</summary>
    private static readonly double[] LimitPresetsMb = [5, 10, 15, 20];
    private const int DefaultLimitIndex = 3; // 20 MB
    private const int CustomLimitIndex = 4;

    /// <summary>Số lần tự xuất lại ở bậc nhẹ hơn khi file thật vẫn vượt giới hạn.</summary>
    private const int MaxExportRetries = 3;

    private readonly IFilePickerService _filePickerService;
    private readonly PdfExporter _pdfExporter;
    private readonly ISizeEstimator _sizeEstimator;
    private readonly TargetSizeSolver _solver;
    private readonly Func<IReadOnlyList<ImageSourceInfo>> _getSources;

    /// <summary>Chờ người dùng ngừng kéo slider / gõ số bao lâu thì mới tính.</summary>
    private static readonly TimeSpan EstimateDebounce = TimeSpan.FromMilliseconds(300);

    // --- Giới hạn và chế độ ---
    private int _limitIndex = DefaultLimitIndex;
    private double _customLimitMb = LimitPresetsMb[DefaultLimitIndex];
    private bool _isAutoMode = true;
    private bool _isAdvancedExpanded;

    // --- Tự chỉnh ---
    private CompressionPreset _preset = CompressionPreset.Balanced;
    private double _customQuality = 85;
    private double _customMaxWidth = 2048;

    // --- Danh sách trang ---
    private int _itemCount;
    private int _pageCount;
    private bool _hasPageRangeErrors;
    private string _fileName = "";
    private string _defaultFileName = FallbackFileName();

    // --- Ước tính ---
    /// <summary>Số đang hiện trên đồng hồ. Trong lúc tính lại vẫn giữ số cũ (làm mờ).</summary>
    private SizeEstimate? _estimate;
    /// <summary>Bậc nén đã chọn ở chế độ tự động; <c>null</c> khi đang tự chỉnh hoặc chưa tính xong.</summary>
    private TargetSizeResult? _autoResult;
    private bool _isEstimating;
    private bool _estimateFailed;

    /// <summary>Huỷ lần ước tính đang chờ/đang chạy. Mỗi lần đổi tuỳ chọn tạo một cái mới.</summary>
    private CancellationTokenSource? _estimateCts;
    private bool _isEstimatePaused;
    private bool _hasPendingEstimate;

    // --- Đang xuất ---
    private bool _isExporting;
    private double _progress;
    private string _progressText = "";

    /// <summary>Huỷ lần xuất đang chạy. Chỉ khác null trong lúc đang xuất.</summary>
    private CancellationTokenSource? _exportCts;

    // --- Kết quả ---
    /// <summary>InfoBar ở chân panel: huỷ, lỗi, hoặc xuất xong nhưng vẫn vượt giới hạn.</summary>
    private bool _hasResult;
    private InfoBarSeverity _resultSeverity;
    private string _resultTitle = "";
    private string _resultMessage = "";
    private string? _resultPath;

    /// <summary>Thẻ "Xong rồi!" (xuất thành công và vừa giới hạn). Đồng hồ chuyển sang hiện dung lượng thật.</summary>
    private bool _isDone;
    private long _doneBytes;
    private QualityGrade _doneGrade;

    /// <param name="getSources">Chụp danh sách trang hiện tại (theo đúng thứ tự trên màn hình).</param>
    public ExportViewModel(
        IFilePickerService filePickerService,
        PdfExporter pdfExporter,
        ISizeEstimator sizeEstimator,
        Func<IReadOnlyList<ImageSourceInfo>> getSources)
    {
        _filePickerService = filePickerService;
        _pdfExporter = pdfExporter;
        _sizeEstimator = sizeEstimator;
        _solver = new TargetSizeSolver(sizeEstimator);
        _getSources = getSources;

        LimitChoices = (ChoiceViewModel[])
        [
            .. LimitPresetsMb.Select((mb, i) => new ChoiceViewModel(i, FileSizeFormatter.FormatMegabytes(mb), OnLimitChosen)),
            new ChoiceViewModel(CustomLimitIndex, "Khác…", OnLimitChosen),
        ];
        LimitChoices[_limitIndex].SetSelected(true);

        // Thứ tự khớp enum CompressionPreset, nên Index dùng được làm giá trị enum.
        PresetChoices = (ChoiceViewModel[])
        [
            new ChoiceViewModel((int)CompressionPreset.Original, "Gốc", OnPresetChosen),
            new ChoiceViewModel((int)CompressionPreset.Balanced, "Cân bằng", OnPresetChosen),
            new ChoiceViewModel((int)CompressionPreset.Compact, "Nhỏ gọn", OnPresetChosen),
            new ChoiceViewModel((int)CompressionPreset.Custom, "Tuỳ chỉnh", OnPresetChosen),
        ];

        ExportCommand = new AsyncRelayCommand(ExportAsync, () => CanExport);
        CancelCommand = new RelayCommand(() => _exportCts?.Cancel(), () => IsExporting);
        OpenResultCommand = new RelayCommand(OpenResult, () => _resultPath is not null);
        OpenFolderCommand = new RelayCommand(OpenFolder, () => _resultPath is not null);
        DismissDoneCommand = new RelayCommand(() => SetDone(false));
        ReturnToAutoCommand = new RelayCommand(() => IsAutoMode = true, () => !IsAutoMode);
        ChooseNextLimitCommand = new RelayCommand(
            () => { if (NextLimitIndex >= 0) OnLimitChosen(LimitChoices[NextLimitIndex]); },
            () => NextLimitIndex >= 0);
    }

    // ===== Bước 2: giới hạn dung lượng =====

    /// <summary>Các chip "2 MB / 5 MB / 10 MB / 20 MB / Khác…".</summary>
    public IReadOnlyList<ChoiceViewModel> LimitChoices { get; }

    /// <summary>Chip "Khác…" đang chọn: hiện ô nhập số MB.</summary>
    public bool IsCustomLimit => _limitIndex == CustomLimitIndex;

    /// <summary>
    /// Số MB người dùng nhập ở ô "Khác…". NumberBox tự giữ giá trị trong khoảng Minimum–Maximum;
    /// ô trống cho ra NaN, khi đó giữ giới hạn cũ.
    /// </summary>
    public double CustomLimitMb
    {
        get => _customLimitMb;
        set
        {
            if (double.IsNaN(value) || value <= 0) return;
            if (SetProperty(ref _customLimitMb, value) && IsCustomLimit) OnInputsChanged();
        }
    }

    /// <summary>Giới hạn đang chọn, tính bằng MB (1 MB = 1.000.000 byte).</summary>
    public double LimitMb => IsCustomLimit ? _customLimitMb : LimitPresetsMb[_limitIndex];

    /// <summary>Giới hạn đang chọn, tính bằng byte. Đồng hồ dung lượng dùng số này.</summary>
    public double LimitBytes => LimitMb * FileSizeFormatter.BytesPerMegabyte;

    private string LimitText => FileSizeFormatter.FormatMegabytes(LimitMb);

    private void OnLimitChosen(ChoiceViewModel choice)
    {
        if (choice.Index == CustomLimitIndex && _limitIndex != CustomLimitIndex)
        {
            // Mở ô "Khác…" với giới hạn đang dùng, người dùng chỉ việc sửa số.
            _customLimitMb = LimitMb;
            OnPropertyChanged(nameof(CustomLimitMb));
        }

        _limitIndex = choice.Index;
        foreach (ChoiceViewModel c in LimitChoices) c.SetSelected(c == choice);
        OnPropertyChanged(nameof(IsCustomLimit));
        OnInputsChanged();
    }

    // ===== Đồng hồ dung lượng =====

    /// <summary>Chữ trên "tab" của đồng hồ.</summary>
    public string MeterTabText => _isDone ? "Dung lượng file PDF đã xuất" : "Dung lượng file PDF ước tính";

    /// <summary>Số to trên đồng hồ: "≈ 14,2 MB" (ước tính) hoặc "13,8 MB" (file thật).</summary>
    public string MeterValueText =>
        _itemCount == 0 ? "0 MB"
        : _isDone ? FileSizeFormatter.Format(_doneBytes)
        : _estimate is null ? "≈ — MB"
        : $"≈ {FileSizeFormatter.Format(_estimate.Bytes)}";

    /// <summary>"/ 20 MB" bên cạnh số to.</summary>
    public string MeterLimitText => $"/ {LimitText}";

    /// <summary>Dung lượng để vẽ thanh đo.</summary>
    public double MeterBytes => _isDone ? _doneBytes : _estimate?.Bytes ?? 0;

    /// <summary>Viên chữ bên phải đồng hồ: "Rất nét", "Vượt giới hạn", "Đang tính…"...</summary>
    public string MeterPillText =>
        _itemCount == 0 ? "Chưa có trang"
        : !_isDone && IsEstimating ? "Đang tính…"
        : IsOverLimit ? "Vượt giới hạn"
        : !_isDone && _estimate is null ? "Chưa tính"
        : GradeText(_isDone ? _doneGrade : CurrentGrade);

    /// <summary>Làm mờ đồng hồ: chưa có trang, hoặc đang tính lại (số cũ vẫn hiện nhưng mờ).</summary>
    public bool IsMeterMuted => _itemCount == 0 || (!_isDone && (IsEstimating || _estimate is null));

    /// <summary>File (ước tính hoặc thật) vượt giới hạn: đồng hồ chuyển màu đỏ.</summary>
    public bool IsOverLimit =>
        _itemCount > 0 && (_isDone ? _doneBytes > LimitBytes
            : IsAutoMode ? _autoResult is { Fits: false }
            : _estimate is not null && _estimate.Bytes > LimitBytes);

    // ===== Câu trạng thái dưới đồng hồ =====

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
            // Số dung lượng đã hiện to trên đồng hồ, câu trạng thái chỉ cần nói kết luận.
            return (StatusTone.Ok, $"File đã vừa giới hạn {LimitText}.", "");
        }

        if (HasValidationError) return (StatusTone.Warning, "Sửa chiều rộng tối đa để tính dung lượng.", ValidationMessage);
        if (_hasPageRangeErrors) return (StatusTone.Warning, "Sửa ô chọn trang để tính dung lượng.", "Ô bị sai có chữ đỏ ngay bên dưới, trong danh sách trang.");
        if (IsEstimating) return (StatusTone.Busy, "Đang tính lại dung lượng…", "");
        if (_estimateFailed || _estimate is null)
        {
            return (StatusTone.Info, "Chưa ước tính được dung lượng.", "Vẫn xuất được. App sẽ kiểm tra dung lượng file thật sau khi xuất.");
        }
        if (IsCannotFit) return (StatusTone.None, "", ""); // khung đỏ "không vừa" đã nói đủ

        if (IsOverLimit)
        {
            return (StatusTone.Warning, $"Vượt giới hạn {LimitText}.", "Chọn mức nén nhẹ hơn để file vừa giới hạn.");
        }

        return (StatusTone.Ok, $"Vừa giới hạn {LimitText}.", "");
    }

    // ===== Không vừa giới hạn (chế độ tự động, bậc nhẹ nhất vẫn vượt) =====

    /// <summary>Hiện khung đỏ "40 trang không vừa 2 MB".</summary>
    public bool IsCannotFit => _itemCount > 0 && !_isDone && IsAutoMode && !IsEstimating && _autoResult is { Fits: false };

    public string CannotFitTitle => $"{_pageCount} trang không vừa {LimitText}";

    public string CannotFitMessage =>
        $"Nén mạnh nhất vẫn còn khoảng {FileSizeFormatter.Format(_autoResult?.Estimate.Bytes ?? 0)}. " +
        "Nén thêm nữa chữ sẽ mờ, khó đọc, nên app dừng ở đây.";

    /// <summary>Chip giới hạn lớn hơn kế tiếp (để gợi ý "Chọn giới hạn 5 MB"); -1 nếu không còn.</summary>
    private int NextLimitIndex => Array.FindIndex(LimitPresetsMb, mb => mb > LimitMb);

    public bool HasNextLimit => NextLimitIndex >= 0;

    public string NextLimitText =>
        NextLimitIndex >= 0 ? $"Chọn giới hạn {FileSizeFormatter.FormatMegabytes(LimitPresetsMb[NextLimitIndex])}" : "";

    public RelayCommand ChooseNextLimitCommand { get; }

    // ===== Tuỳ chỉnh nâng cao =====

    /// <summary>TwoWay với Expander.IsExpanded. Mở ra thì đồng hồ thu gọn để đủ chỗ.</summary>
    public bool IsAdvancedExpanded
    {
        get => _isAdvancedExpanded;
        set => SetProperty(ref _isAdvancedExpanded, value);
    }

    /// <summary>Ẩn phần nâng cao khi đang báo "không vừa", để người dùng tập trung vào hai cách xử lý.</summary>
    public bool CanShowAdvanced => !IsCannotFit;

    /// <summary>
    /// true: app tự chọn mức nén theo giới hạn. Chọn preset hoặc chỉnh slider thì tắt (tự chỉnh);
    /// nút "Về tự động" bật lại.
    /// </summary>
    public bool IsAutoMode
    {
        get => _isAutoMode;
        private set
        {
            if (!SetProperty(ref _isAutoMode, value)) return;

            // Tự động thì không preset nào được chọn: bấm vào preset nào cũng là chuyển sang tự chỉnh.
            foreach (ChoiceViewModel c in PresetChoices) c.SetSelected(!value && c.Index == (int)_preset);
            OnPropertiesChanged(nameof(IsManualMode), nameof(AdvancedHintText), nameof(IsCustom),
                nameof(ValidationMessage), nameof(HasValidationError), nameof(IsValid));
            ReturnToAutoCommand.NotifyCanExecuteChanged();
            OnInputsChanged();
        }
    }

    /// <summary>x:Bind không có toán tử "!", nên cần property ngược.</summary>
    public bool IsManualMode => !IsAutoMode;

    /// <summary>Chữ nhỏ bên phải tiêu đề "Tuỳ chỉnh nâng cao".</summary>
    public string AdvancedHintText => IsAutoMode ? "Chế độ nén tự động" : "Chế độ tự chỉnh";

    public RelayCommand ReturnToAutoCommand { get; }

    /// <summary>Các chip "Gốc / Cân bằng / Nhỏ gọn / Tuỳ chỉnh".</summary>
    public IReadOnlyList<ChoiceViewModel> PresetChoices { get; }

    /// <summary>Slider và ô chiều rộng chỉ hiện khi đang tự chỉnh với "Tuỳ chỉnh".</summary>
    public bool IsCustom => !IsAutoMode && _preset == CompressionPreset.Custom;

    private void OnPresetChosen(ChoiceViewModel choice)
    {
        var preset = (CompressionPreset)choice.Index;

        // Chuyển sang Tuỳ chỉnh: lấy giá trị đang dùng (bậc tự động, hoặc preset đang chọn) làm điểm xuất phát,
        // người dùng chỉ việc chỉnh thêm thay vì bắt đầu từ con số lạ.
        if (preset == CompressionPreset.Custom && !IsCustom)
        {
            ExportOptions current = ToOptions();
            _customQuality = current.Quality;
            _customMaxWidth = current.MaxWidth ?? double.NaN;
            OnPropertiesChanged(nameof(CustomQuality), nameof(CustomMaxWidth));
        }

        _preset = preset;
        foreach (ChoiceViewModel c in PresetChoices) c.SetSelected(c == choice);
        OnPropertiesChanged(nameof(IsCustom), nameof(ValidationMessage), nameof(HasValidationError), nameof(IsValid));

        if (IsAutoMode) IsAutoMode = false; // setter tự gọi OnInputsChanged
        else OnInputsChanged();
    }

    /// <summary>Slider.Value là double, nên property cũng là double.</summary>
    public double CustomQuality
    {
        get => _customQuality;
        set
        {
            // Slider báo giá trị liên tục khi kéo; debounce trong RequestEstimate gom lại thành một lần tính.
            if (SetProperty(ref _customQuality, value) && IsCustom) OnInputsChanged();
        }
    }

    /// <summary>
    /// NumberBox.Value là double; ô trống cho ra NaN, nghĩa là "giữ nguyên chiều rộng".
    /// Lưu ý: NaN != NaN, nhưng EqualityComparer&lt;double&gt; coi hai NaN là bằng nhau,
    /// nên SetProperty không báo thừa khi ô vẫn trống.
    /// </summary>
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

    /// <summary>Chuỗi rỗng nghĩa là hợp lệ.</summary>
    public string ValidationMessage =>
        IsCustom && !double.IsNaN(CustomMaxWidth) && CustomMaxWidth is < MinMaxWidth or > MaxMaxWidth
            ? $"Chiều rộng tối đa phải từ {MinMaxWidth} đến {MaxMaxWidth} px (để trống nếu giữ nguyên)."
            : "";

    public bool HasValidationError => ValidationMessage.Length > 0;

    public bool IsValid => !HasValidationError;

    // ===== Bước 3: tên file =====

    /// <summary>
    /// Chữ người dùng gõ vào ô "Đặt tên file" (không cần gõ ".pdf"). Để trống thì dùng <see cref="DefaultFileName"/>.
    /// Bind với UpdateSourceTrigger=PropertyChanged nên setter chạy sau mỗi phím gõ, lỗi hiện ngay.
    /// </summary>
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

    /// <summary>Tên gợi ý (PlaceholderText): tên ảnh đầu tiên, hoặc "ImageMerger_yyyy-MM-dd".</summary>
    public string DefaultFileName
    {
        get => _defaultFileName;
        private set => SetProperty(ref _defaultFileName, value);
    }

    /// <summary>Tên file sẽ gợi ý cho FileSavePicker: đã trim, bỏ ".pdf" người dùng tự gõ, trống thì lấy tên mặc định.</summary>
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

    /// <summary>Chuỗi rỗng nghĩa là tên hợp lệ.</summary>
    public string FileNameError =>
        ResolvedFileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            ? "Tên file không được chứa các ký tự \\ / : * ? \" < > |"
            : "";

    public bool HasFileNameError => FileNameError.Length > 0;

    // ===== Nút Xuất PDF =====

    /// <summary>
    /// Điều kiện bật nút Xuất. Chế độ tự động phải chờ tính xong (mới biết bậc nén), và tắt khi không thể vừa giới hạn.
    /// Chế độ tự chỉnh vẫn cho xuất khi vượt giới hạn (người dùng đã được cảnh báo), giống trước đây.
    /// </summary>
    private bool CanExport =>
        _itemCount > 0 && IsValid && !_hasPageRangeErrors && !HasFileNameError && !IsExporting
        && !(IsAutoMode && IsEstimating) && !IsCannotFit;

    /// <summary>Dòng chữ nhỏ dưới nút Xuất khi nút bị tắt, giải thích vì sao.</summary>
    public string ExportBlockedText =>
        _itemCount == 0 ? "Cần ít nhất 1 trang để xuất."
        : IsCannotFit ? "Chưa xuất được vì file sẽ vượt giới hạn."
        : _hasPageRangeErrors ? "Sửa ô chọn trang để xuất."
        : HasValidationError ? "Sửa chiều rộng tối đa để xuất."
        : "";

    public bool HasExportBlockedText => ExportBlockedText.Length > 0;

    /// <summary>Phím tắt Ctrl+E và nút "Xuất PDF" đều gọi command này.</summary>
    public AsyncRelayCommand ExportCommand { get; }

    // ===== Đang xuất =====

    public bool IsExporting
    {
        get => _isExporting;
        private set
        {
            if (SetProperty(ref _isExporting, value))
            {
                OnPropertiesChanged(nameof(IsNotExporting), nameof(IsFooterIdle));
                CancelCommand.NotifyCanExecuteChanged();
                RaiseExportStateChanged();
            }
        }
    }

    /// <summary>x:Bind không có toán tử "!": danh sách trang chỉ sửa được khi không đang xuất.</summary>
    public bool IsNotExporting => !IsExporting;

    /// <summary>Tiến độ xuất, 0–100, bind vào ProgressBar.</summary>
    public double Progress
    {
        get => _progress;
        private set
        {
            if (SetProperty(ref _progress, value)) OnPropertyChanged(nameof(ProgressPercentText));
        }
    }

    public string ProgressPercentText => $"{Progress:0}%";

    /// <summary>Ví dụ "Đang tạo file PDF", hoặc "Đang nén thêm cho vừa giới hạn" khi phải xuất lại.</summary>
    public string ProgressText
    {
        get => _progressText;
        private set => SetProperty(ref _progressText, value);
    }

    /// <summary>Nút "Huỷ" cạnh thanh tiến độ: huỷ <see cref="_exportCts"/> của lần xuất đang chạy.</summary>
    public RelayCommand CancelCommand { get; }

    // ===== Kết quả =====

    /// <summary>Chân panel đang ở trạng thái thường (tên file + nút Xuất).</summary>
    public bool IsFooterIdle => !IsExporting && !_isDone;

    /// <summary>Thẻ "Xong rồi! Sẵn sàng để nộp".</summary>
    public bool IsDone => _isDone;

    /// <summary>Tên file vừa xuất, ví dụ "Ho_so.pdf".</summary>
    public string ResultFileName => _resultPath is null ? "" : Path.GetFileName(_resultPath);

    /// <summary>Ví dụ "Lưu tại: D:\Hồ sơ".</summary>
    public string ResultFolderText => _resultPath is null ? "" : $"Lưu tại: {Path.GetDirectoryName(_resultPath)}";

    /// <summary>TwoWay: InfoBar tự đặt lại false khi người dùng bấm nút đóng.</summary>
    public bool HasResult
    {
        get => _hasResult;
        set => SetProperty(ref _hasResult, value);
    }

    /// <summary>Informational khi huỷ; Warning khi file thật vẫn vượt giới hạn; Error khi lỗi.</summary>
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

    /// <summary>Nút "Mở file" trong InfoBar chỉ hiện khi đã có file.</summary>
    public bool CanOpenResult => _resultPath is not null;

    public RelayCommand OpenResultCommand { get; }

    public RelayCommand OpenFolderCommand { get; }

    /// <summary>Nút "Quay lại" trên thẻ "Xong rồi!": đóng thẻ, trở về tên file + nút Xuất.</summary>
    public RelayCommand DismissDoneCommand { get; }

    // ===== MainViewModel gọi =====

    /// <summary>
    /// MainViewModel gọi mỗi khi danh sách ảnh đổi: bật/tắt nút Xuất và cập nhật tên file mặc định.
    /// Chỉ đổi tên mặc định khi danh sách đi từ trống sang có ảnh, để tên không nhảy lung tung khi sắp xếp.
    /// Khi danh sách bị xoá hết thì quên luôn tên người dùng đã gõ (coi như bắt đầu bộ ảnh mới).
    /// </summary>
    /// <param name="count">Số ảnh / file PDF hiện có.</param>
    /// <param name="firstItemPath">Đường dẫn ảnh đầu tiên, <c>null</c> nếu danh sách trống.</param>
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

        // Sắp xếp lại cũng gọi vào đây. Tính lại vẫn rẻ vì bản mẫu và bpp đã được cache.
        OnInputsChanged();
    }

    /// <summary>Tổng số trang của file xuất (một file PDF đóng góp nhiều trang), cho câu "40 trang không vừa 2 MB".</summary>
    public void SetPageCount(int pageCount)
    {
        _pageCount = pageCount;
        OnPropertyChanged(nameof(CannotFitTitle));
    }

    /// <summary>
    /// MainViewModel gọi khi ô chọn trang của một file PDF đổi, hoặc khi danh sách đổi.
    /// Còn ô nào sai thì tắt nút Xuất và không ước tính. Lựa chọn trang đổi thì dung lượng cũng đổi, nên tính lại.
    /// </summary>
    /// <param name="hasErrors">Có ít nhất một file PDF đang nhập sai ô chọn trang.</param>
    public void SetPageRangeErrors(bool hasErrors)
    {
        _hasPageRangeErrors = hasErrors;
        OnInputsChanged();
    }

    /// <summary>
    /// Tạm dừng ước tính, ví dụ trong lúc nhận ảnh từ điện thoại: ảnh tới lần lượt cách nhau
    /// vài giây (lâu hơn debounce), nên nếu không dừng thì mỗi ảnh lại huỷ lần tính trước để tính lại từ đầu.
    /// </summary>
    public void PauseEstimates() => _isEstimatePaused = true;

    /// <summary>Hết tạm dừng. Nếu danh sách hay tuỳ chọn đã đổi trong lúc dừng thì tính lại một lần.</summary>
    public void ResumeEstimates()
    {
        _isEstimatePaused = false;
        if (!_hasPendingEstimate) return;

        _hasPendingEstimate = false;
        RequestEstimate();
    }

    // ===== Ước tính =====

    public bool IsEstimating
    {
        get => _isEstimating;
        private set => SetProperty(ref _isEstimating, value);
    }

    /// <summary>
    /// Danh sách, giới hạn hoặc mức nén vừa đổi: thẻ "Xong rồi!" không còn đúng với dữ liệu mới nên đóng lại,
    /// rồi tính lại dung lượng.
    /// </summary>
    private void OnInputsChanged()
    {
        SetDone(false);
        RequestEstimate();
    }

    /// <summary>
    /// Xin tính lại dung lượng. Gọi bao nhiêu lần cũng được: lần gọi mới huỷ lần trước,
    /// và việc tính chỉ bắt đầu sau <see cref="EstimateDebounce"/> không có thay đổi nào nữa (debounce).
    /// </summary>
    private void RequestEstimate()
    {
        // Không Dispose CTS cũ ở đây: lần chạy cũ có thể vẫn đang dùng token của nó.
        // Lần chạy nào tự Dispose CTS của mình trong finally.
        _estimateCts?.Cancel();

        if (_isEstimatePaused)
        {
            _hasPendingEstimate = true; // tính một lần khi ResumeEstimates
            return;
        }

        if (_itemCount == 0 || !IsValid || _hasPageRangeErrors)
        {
            _estimateCts = null;
            IsEstimating = false;
            _estimate = null;
            _autoResult = null;
            _estimateFailed = false;
            RaiseDisplayChanged();
            return;
        }

        var cts = new CancellationTokenSource();
        _estimateCts = cts;
        IsEstimating = true;
        RaiseDisplayChanged();

        // Không await: setter của property không thể async. RunEstimateAsync tự bắt mọi lỗi.
        _ = RunEstimateAsync(cts);
    }

    /// <summary>
    /// Chờ debounce rồi ước tính. Tự động: tìm bậc nén vừa giới hạn. Tự chỉnh: ước tính đúng mức đang chọn.
    ///
    /// Hàm này chạy trên UI thread. Việc nặng nằm trong <c>_sizeEstimator.EstimateAsync</c> (Task.Run, luồng nền);
    /// sau mỗi <c>await</c>, SynchronizationContext của WinUI đưa code quay lại UI thread, nên gán property ở đây
    /// là an toàn mà không cần DispatcherQueue.TryEnqueue.
    /// </summary>
    private async Task RunEstimateAsync(CancellationTokenSource cts)
    {
        CancellationToken token = cts.Token;
        try
        {
            // Task.Delay nhận token: bị huỷ trong lúc chờ thì ném OperationCanceledException ngay.
            await Task.Delay(EstimateDebounce, token);

            // Chụp danh sách và tuỳ chọn tại thời điểm bắt đầu tính.
            IReadOnlyList<ImageSourceInfo> sources = _getSources();

            if (IsAutoMode)
            {
                TargetSizeResult result = await _solver.SolveAsync(sources, (long)LimitBytes, 0, token);
                // Có thể lần tính này vừa xong đúng lúc bị huỷ: kiểm tra lại để không ghi đè kết quả của lần mới hơn.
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
            _estimateFailed = false;
        }
        catch (OperationCanceledException)
        {
            // Đã có lần tính mới thay thế, hoặc danh sách trống: không làm gì.
        }
        catch (Exception ex)
        {
            // Ước tính lỗi không được làm sập app hay chặn việc xuất: vẫn xuất được, sau đó kiểm tra dung lượng thật.
            Debug.WriteLine($"[SizeEstimate] Lỗi: {ex}");
            _estimate = null;
            _autoResult = null;
            _estimateFailed = true;
        }
        finally
        {
            // Chỉ lần chạy mới nhất mới được tắt trạng thái "đang tính".
            if (_estimateCts == cts)
            {
                _estimateCts = null;
                IsEstimating = false;
            }
            cts.Dispose();
            RaiseDisplayChanged();
        }
    }

    // ===== Xuất =====

    /// <summary>
    /// Mở FileSavePicker rồi xuất. Mỗi lần xuất tạo một <see cref="CancellationTokenSource"/> mới;
    /// <see cref="CancelCommand"/> gọi <c>Cancel()</c> trên nó, và exporter dừng ở lần kiểm tra token kế tiếp.
    ///
    /// Chế độ tự động: nếu file thật vẫn vượt giới hạn (ước tính sai), tự xuất lại ở bậc nhẹ hơn,
    /// tối đa <see cref="MaxExportRetries"/> lần. Nhờ vậy file không bao giờ vượt giới hạn mà không báo.
    /// </summary>
    private async Task ExportAsync()
    {
        // Chụp mọi lựa chọn tại thời điểm bấm Xuất.
        bool isAuto = IsAutoMode;
        int stepIndex = _autoResult?.StepIndex ?? 0;
        ExportOptions options = ToOptions();
        long limitBytes = (long)LimitBytes;
        QualityGrade grade = CurrentGrade;
        // Chỉ so sánh khi số ước tính khớp với tuỳ chọn đang xuất (không đang tính dở).
        SizeEstimate? estimate = IsEstimating ? null : _estimate;

        string? outputPath = await _filePickerService.PickSaveFileAsync(ResolvedFileName, "Tệp PDF", FileExtension);
        if (outputPath is null) return;

        IReadOnlyList<ImageSourceInfo> sources = _getSources();

        // Progress<T> tạo trên UI thread sẽ gọi callback trên UI thread,
        // nên exporter báo tiến độ từ luồng nền vẫn cập nhật property an toàn.
        var progress = new Progress<double>(value => Progress = value * 100);

        _exportCts = new CancellationTokenSource();
        Progress = 0;
        ProgressText = "Đang tạo file PDF";
        HasResult = false;
        IsExporting = true;
        try
        {
            int pageCount = await _pdfExporter.ExportAsync(sources, outputPath, options, progress, _exportCts.Token);
            long size = new FileInfo(outputPath).Length;
            if (estimate is not null) LogEstimateAccuracy(options, pageCount, estimate, size);

            int lastStep = CompressionLadder.Steps.Count - 1;
            for (int retry = 0; isAuto && size > limitBytes && stepIndex < lastStep && retry < MaxExportRetries; retry++)
            {
                stepIndex++;
                CompressionStep step = CompressionLadder.Steps[stepIndex];
                options = step.ToOptions();
                grade = step.Grade;
                Progress = 0;
                ProgressText = "File còn hơi nặng, đang nén thêm cho vừa";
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
                    $"Đã lưu {Path.GetFileName(outputPath)}, nhưng file nặng {FileSizeFormatter.Format(size)}, vượt giới hạn {FileSizeFormatter.Format(limitBytes)}",
                    "Hãy bỏ bớt vài trang hoặc chọn giới hạn lớn hơn rồi xuất lại.",
                    outputPath);
            }
        }
        catch (OperationCanceledException)
        {
            ShowResult(InfoBarSeverity.Informational, "Đã huỷ xuất file", "", null);
        }
        catch (Exception ex)
        {
            // Ranh giới với UI: mọi lỗi (file hỏng, ổ đầy, không có quyền ghi...) đều báo cho người dùng.
            ShowResult(InfoBarSeverity.Error, "Xuất file thất bại", ex.Message, null);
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

    /// <summary>Bật/tắt thẻ "Xong rồi!". Đồng hồ và câu trạng thái đổi theo, nên báo lại toàn bộ phần hiển thị.</summary>
    private void SetDone(bool isDone)
    {
        if (_isDone == isDone) return;
        _isDone = isDone;
        OnPropertiesChanged(nameof(IsDone), nameof(IsFooterIdle));
        RaiseDisplayChanged();
    }

    private void ShowResult(InfoBarSeverity severity, string title, string message, string? path)
    {
        ResultSeverity = severity;
        ResultTitle = title;
        ResultMessage = message;
        SetResultPath(path);
        HasResult = true;
    }

    private void SetResultPath(string? path)
    {
        _resultPath = path;
        OnPropertiesChanged(nameof(CanOpenResult), nameof(ResultFileName), nameof(ResultFolderText));
        OpenResultCommand.NotifyCanExecuteChanged();
        OpenFolderCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Mở file PDF bằng ứng dụng mặc định của Windows.
    /// UseShellExecute = true: để Windows tự chọn ứng dụng theo đuôi file, giống double-click trong Explorer.
    /// </summary>
    private void OpenResult()
    {
        if (_resultPath is null) return;
        try
        {
            Process.Start(new ProcessStartInfo(_resultPath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowResult(InfoBarSeverity.Error, "Không mở được file", ex.Message, null);
        }
    }

    /// <summary>Mở Explorer ở thư mục chứa file và chọn sẵn file đó ("/select,").</summary>
    private void OpenFolder()
    {
        if (_resultPath is null) return;
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{_resultPath}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowResult(InfoBarSeverity.Error, "Không mở được thư mục", ex.Message, null);
        }
    }

    // ===== Tuỳ chọn cụ thể =====

    /// <summary>Gom mọi lựa chọn thành ExportOptions cụ thể cho exporter.</summary>
    public ExportOptions ToOptions() =>
        IsAutoMode
            ? (_autoResult?.Step ?? CompressionLadder.Steps[0]).ToOptions()
            : new ExportOptions { Preset = _preset, Quality = CurrentSettings().PdfQuality, MaxWidth = CurrentSettings().MaxWidth };

    /// <summary>Giá trị của preset đang chọn; với Tuỳ chỉnh thì lấy từ các control.</summary>
    private PresetSettings CurrentSettings()
    {
        if (_preset != CompressionPreset.Custom) return PresetSettings.For(_preset);

        int quality = (int)Math.Round(CustomQuality);
        int? maxWidth = double.IsNaN(CustomMaxWidth) ? null : (int)CustomMaxWidth;
        return new PresetSettings(quality, maxWidth);
    }

    /// <summary>Chất lượng bằng chữ của mức nén đang dùng.</summary>
    private QualityGrade CurrentGrade =>
        IsAutoMode ? _autoResult?.Step.Grade ?? QualityGrade.VerySharp : GradeFor(CurrentSettings());

    /// <summary>Xếp loại một mức nén tự chỉnh theo cùng mốc với thang tự động (xem CompressionLadder).</summary>
    private static QualityGrade GradeFor(PresetSettings s) =>
        s.PdfQuality >= 85 && s.MaxWidth is null or >= 2560 ? QualityGrade.VerySharp
        : s.PdfQuality >= 75 && s.MaxWidth is null or >= 1600 ? QualityGrade.Sharp
        : QualityGrade.Readable;

    private static string GradeText(QualityGrade grade) => grade switch
    {
        QualityGrade.VerySharp => "Rất nét",
        QualityGrade.Sharp => "Nét",
        _ => "Đủ đọc",
    };

    // ===== Báo thay đổi =====

    /// <summary>Báo cho View mọi chữ/trạng thái tính từ kết quả ước tính, giới hạn và trạng thái xong.</summary>
    private void RaiseDisplayChanged()
    {
        OnPropertiesChanged(
            nameof(LimitMb), nameof(LimitBytes),
            nameof(MeterTabText), nameof(MeterValueText), nameof(MeterLimitText), nameof(MeterBytes),
            nameof(MeterPillText), nameof(IsMeterMuted), nameof(IsOverLimit),
            nameof(StatusTone), nameof(StatusTitle), nameof(StatusDetail), nameof(HasStatus), nameof(HasStatusDetail),
            nameof(IsStatusOk), nameof(IsStatusBusy), nameof(IsStatusInfo), nameof(IsStatusWarning),
            nameof(IsCannotFit), nameof(CanShowAdvanced), nameof(CannotFitTitle), nameof(CannotFitMessage),
            nameof(HasNextLimit), nameof(NextLimitText));
        ChooseNextLimitCommand.NotifyCanExecuteChanged();
        RaiseExportStateChanged();
    }

    private void RaiseExportStateChanged()
    {
        OnPropertiesChanged(nameof(ExportBlockedText), nameof(HasExportBlockedText));
        ExportCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Sai số của ước tính so với thực tế, tính bằng %. Dương = ước tính cao hơn thực tế.</summary>
    private static double PercentError(long estimated, long actual) =>
        actual > 0 ? 100.0 * (estimated - actual) / actual : 0;

    /// <summary>
    /// Ghi cặp ước tính/thực tế ra cửa sổ Output của Visual Studio (chỉ hiện khi chạy Debug).
    /// Dùng để chọn <c>SampleSizeEstimator.ScaleExponent</c>: xuất khoảng 5 bộ ảnh khác nhau,
    /// lấy giá trị "k gợi ý" ở giữa các lần đo. k gợi ý là số mũ làm ước tính khớp đúng lần xuất này:
    /// thực tế ≈ chưa hiệu chỉnh × scale^(-k), suy ra k = -ln(thực tế / chưa hiệu chỉnh) / ln(scale).
    /// </summary>
    private static void LogEstimateAccuracy(ExportOptions options, int pageCount, SizeEstimate estimate, long actual)
    {
        string suggestedK = estimate.TypicalScale > 1.5
            ? (-Math.Log((double)actual / estimate.UncorrectedBytes) / Math.Log(estimate.TypicalScale)).ToString("0.000")
            : "n/a (ảnh gần bằng bản mẫu)";

        Debug.WriteLine(
            $"[SizeEstimate] q={options.Quality} maxWidth={options.MaxWidth?.ToString() ?? "giữ nguyên"} pages={pageCount} " +
            $"estimate={estimate.Bytes} actual={actual} error={PercentError(estimate.Bytes, actual):+0.0;-0.0}% " +
            $"uncorrected={estimate.UncorrectedBytes} scale={estimate.TypicalScale:0.0} k gợi ý={suggestedK}");
    }

    private static string FallbackFileName() => $"ImageMerger_{DateTime.Now:yyyy-MM-dd}";
}
