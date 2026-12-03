using ImageMerger.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ImageMerger.Views;

/// <summary>
/// Đồng hồ dung lượng: số ước tính so với giới hạn, kèm thước 0 → 120% giới hạn.
/// Chỉ lo phần vẽ; mọi chữ (số, viên "Rất nét"...) do ViewModel tính sẵn và truyền vào qua property.
///
/// DependencyProperty: kiểu property đặc biệt của XAML, hỗ trợ binding và báo khi đổi giá trị.
/// Property thường (get/set) của một control không bind vào được, nên control tự viết phải khai báo kiểu này.
/// </summary>
public sealed partial class SizeMeter : UserControl
{
    /// <summary>Thước dài 120% giới hạn: thấy rõ file vượt bao nhiêu.</summary>
    private const double RulerSpan = 1.2;

    public SizeMeter()
    {
        InitializeComponent();
        Loaded += (_, _) => UpdateVisuals();
    }

    // ----- Chữ (chỉ hiển thị, x:Bind trong SizeMeter.xaml đọc trực tiếp) -----

    public static readonly DependencyProperty TabTextProperty =
        DependencyProperty.Register(nameof(TabText), typeof(string), typeof(SizeMeter), new PropertyMetadata(""));

    /// <summary>Chữ trên tab, ví dụ "Dung lượng file PDF ước tính".</summary>
    public string TabText
    {
        get => (string)GetValue(TabTextProperty);
        set => SetValue(TabTextProperty, value);
    }

    public static readonly DependencyProperty ValueTextProperty =
        DependencyProperty.Register(nameof(ValueText), typeof(string), typeof(SizeMeter), new PropertyMetadata(""));

    /// <summary>Số to, ví dụ "≈ 14,2 MB".</summary>
    public string ValueText
    {
        get => (string)GetValue(ValueTextProperty);
        set => SetValue(ValueTextProperty, value);
    }

    public static readonly DependencyProperty LimitTextProperty =
        DependencyProperty.Register(nameof(LimitText), typeof(string), typeof(SizeMeter), new PropertyMetadata(""));

    /// <summary>Ví dụ "/ 20 MB".</summary>
    public string LimitText
    {
        get => (string)GetValue(LimitTextProperty);
        set => SetValue(LimitTextProperty, value);
    }

    public static readonly DependencyProperty PillTextProperty =
        DependencyProperty.Register(nameof(PillText), typeof(string), typeof(SizeMeter), new PropertyMetadata(""));

    /// <summary>Viên chữ bên phải: "Rất nét", "Vượt giới hạn", "Đang tính…".</summary>
    public string PillText
    {
        get => (string)GetValue(PillTextProperty);
        set => SetValue(PillTextProperty, value);
    }

    // ----- Số và trạng thái (đổi thì vẽ lại) -----

    public static readonly DependencyProperty SizeBytesProperty =
        DependencyProperty.Register(nameof(SizeBytes), typeof(double), typeof(SizeMeter), new PropertyMetadata(0.0, OnVisualPropertyChanged));

    /// <summary>Dung lượng (byte) để tính độ dài phần tô.</summary>
    public double SizeBytes
    {
        get => (double)GetValue(SizeBytesProperty);
        set => SetValue(SizeBytesProperty, value);
    }

    public static readonly DependencyProperty LimitBytesProperty =
        DependencyProperty.Register(nameof(LimitBytes), typeof(double), typeof(SizeMeter), new PropertyMetadata(20_000_000.0, OnVisualPropertyChanged));

    /// <summary>Giới hạn (byte, 1 MB = 1.000.000 byte). Quyết định nhãn các vạch chia.</summary>
    public double LimitBytes
    {
        get => (double)GetValue(LimitBytesProperty);
        set => SetValue(LimitBytesProperty, value);
    }

    public static readonly DependencyProperty IsOverLimitProperty =
        DependencyProperty.Register(nameof(IsOverLimit), typeof(bool), typeof(SizeMeter), new PropertyMetadata(false, OnVisualPropertyChanged));

    /// <summary>Vượt giới hạn: số, viên chữ và phần tô chuyển đỏ.</summary>
    public bool IsOverLimit
    {
        get => (bool)GetValue(IsOverLimitProperty);
        set => SetValue(IsOverLimitProperty, value);
    }

    public static readonly DependencyProperty IsMutedProperty =
        DependencyProperty.Register(nameof(IsMuted), typeof(bool), typeof(SizeMeter), new PropertyMetadata(false, OnVisualPropertyChanged));

    /// <summary>Đang tính lại hoặc chưa có trang: làm mờ số và phần tô.</summary>
    public bool IsMuted
    {
        get => (bool)GetValue(IsMutedProperty);
        set => SetValue(IsMutedProperty, value);
    }

    public static readonly DependencyProperty IsCompactProperty =
        DependencyProperty.Register(nameof(IsCompact), typeof(bool), typeof(SizeMeter), new PropertyMetadata(false, OnVisualPropertyChanged));

    /// <summary>Bản thu gọn một dòng (khi mở "Tuỳ chỉnh nâng cao").</summary>
    public bool IsCompact
    {
        get => (bool)GetValue(IsCompactProperty);
        set => SetValue(IsCompactProperty, value);
    }

    /// <summary>Callback chung của các DependencyProperty: giá trị nào đổi cũng vẽ lại.</summary>
    private static void OnVisualPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((SizeMeter)d).UpdateVisuals();

    private void OnRulerSizeChanged(object sender, SizeChangedEventArgs e) => UpdateGeometry();

    private void UpdateVisuals()
    {
        // Muted ưu tiên hơn Over: đang tính thì chưa biết có vượt hay không.
        string tone = IsMuted ? "Muted" : IsOverLimit ? "Over" : "Normal";
        VisualStateManager.GoToState(this, tone, useTransitions: false);
        VisualStateManager.GoToState(this, IsCompact ? "Compact" : "Full", useTransitions: false);
        UpdateTickLabels();
        UpdateGeometry();
    }

    /// <summary>Nhãn vạch chia ở 0, ¼, ½, ¾ giới hạn, ví dụ 0 / 5 / 10 / 15 và "20 MB · giới hạn".</summary>
    private void UpdateTickLabels()
    {
        double limitMb = LimitBytes / FileSizeFormatter.BytesPerMegabyte;
        TickLabel1.Text = FileSizeFormatter.FormatNumber(limitMb / 4);
        TickLabel2.Text = FileSizeFormatter.FormatNumber(limitMb / 2);
        TickLabel3.Text = FileSizeFormatter.FormatNumber(limitMb * 3 / 4);
        LimitLabel.Text = $"{FileSizeFormatter.FormatMegabytes(limitMb)} · giới hạn";
    }

    /// <summary>Độ dài phần tô và vị trí vạch chia, tính theo chiều rộng thật của thước.</summary>
    private void UpdateGeometry()
    {
        double ratio = LimitBytes > 0 ? Math.Clamp(SizeBytes / (LimitBytes * RulerSpan), 0, 1) : 0;
        Fill.Width = ratio * Ruler.ActualWidth;
        CompactFill.Width = ratio * CompactBar.ActualWidth;

        double width = Ruler.ActualWidth;
        if (width <= 0) return;

        // Vị trí trên thước của 0, ¼, ½, ¾ giới hạn và của giới hạn.
        double X(double fractionOfLimit) => fractionOfLimit / RulerSpan * width;

        Canvas.SetLeft(Tick1, X(0.25));
        Canvas.SetLeft(Tick2, X(0.5));
        Canvas.SetLeft(Tick3, X(0.75));
        PlaceLabel(TickLabel0, 0, width);
        PlaceLabel(TickLabel1, X(0.25), width);
        PlaceLabel(TickLabel2, X(0.5), width);
        PlaceLabel(TickLabel3, X(0.75), width);
        PlaceLabel(LimitLabel, X(1), width);
    }

    /// <summary>Căn giữa nhãn quanh vạch, nhưng không để nhãn tràn ra ngoài hai mép thước.</summary>
    private static void PlaceLabel(TextBlock label, double x, double rulerWidth)
    {
        // Measure: hỏi TextBlock cần rộng bao nhiêu cho chữ hiện tại (chữ vừa đổi thì ActualWidth chưa kịp cập nhật).
        label.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        double labelWidth = label.DesiredSize.Width;
        Canvas.SetLeft(label, Math.Clamp(x - labelWidth / 2, 0, Math.Max(0, rulerWidth - labelWidth)));
    }
}
