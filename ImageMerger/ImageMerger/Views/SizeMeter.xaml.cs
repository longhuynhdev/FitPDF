using ImageMerger.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ImageMerger.Views;

/// <summary>Displays file size against a 0-120% limit ruler.</summary>
public sealed partial class SizeMeter : UserControl
{
    private const double RulerSpan = 1.2;

    public SizeMeter()
    {
        InitializeComponent();
        Loaded += (_, _) => UpdateVisuals();
    }

    public static readonly DependencyProperty TabTextProperty =
        DependencyProperty.Register(nameof(TabText), typeof(string), typeof(SizeMeter), new PropertyMetadata(""));

    public string TabText
    {
        get => (string)GetValue(TabTextProperty);
        set => SetValue(TabTextProperty, value);
    }

    public static readonly DependencyProperty ValueTextProperty =
        DependencyProperty.Register(nameof(ValueText), typeof(string), typeof(SizeMeter), new PropertyMetadata(""));

    public string ValueText
    {
        get => (string)GetValue(ValueTextProperty);
        set => SetValue(ValueTextProperty, value);
    }

    public static readonly DependencyProperty LimitTextProperty =
        DependencyProperty.Register(nameof(LimitText), typeof(string), typeof(SizeMeter), new PropertyMetadata(""));

    public string LimitText
    {
        get => (string)GetValue(LimitTextProperty);
        set => SetValue(LimitTextProperty, value);
    }

    public static readonly DependencyProperty PillTextProperty =
        DependencyProperty.Register(nameof(PillText), typeof(string), typeof(SizeMeter), new PropertyMetadata(""));

    public string PillText
    {
        get => (string)GetValue(PillTextProperty);
        set => SetValue(PillTextProperty, value);
    }

    public static readonly DependencyProperty SizeBytesProperty =
        DependencyProperty.Register(nameof(SizeBytes), typeof(double), typeof(SizeMeter), new PropertyMetadata(0.0, OnVisualPropertyChanged));

    public double SizeBytes
    {
        get => (double)GetValue(SizeBytesProperty);
        set => SetValue(SizeBytesProperty, value);
    }

    public static readonly DependencyProperty LimitBytesProperty =
        DependencyProperty.Register(nameof(LimitBytes), typeof(double), typeof(SizeMeter), new PropertyMetadata(20_000_000.0, OnVisualPropertyChanged));

    public double LimitBytes
    {
        get => (double)GetValue(LimitBytesProperty);
        set => SetValue(LimitBytesProperty, value);
    }

    public static readonly DependencyProperty IsOverLimitProperty =
        DependencyProperty.Register(nameof(IsOverLimit), typeof(bool), typeof(SizeMeter), new PropertyMetadata(false, OnVisualPropertyChanged));

    public bool IsOverLimit
    {
        get => (bool)GetValue(IsOverLimitProperty);
        set => SetValue(IsOverLimitProperty, value);
    }

    public static readonly DependencyProperty IsMutedProperty =
        DependencyProperty.Register(nameof(IsMuted), typeof(bool), typeof(SizeMeter), new PropertyMetadata(false, OnVisualPropertyChanged));

    public bool IsMuted
    {
        get => (bool)GetValue(IsMutedProperty);
        set => SetValue(IsMutedProperty, value);
    }

    public static readonly DependencyProperty IsCompactProperty =
        DependencyProperty.Register(nameof(IsCompact), typeof(bool), typeof(SizeMeter), new PropertyMetadata(false, OnVisualPropertyChanged));

    public bool IsCompact
    {
        get => (bool)GetValue(IsCompactProperty);
        set => SetValue(IsCompactProperty, value);
    }

    private static void OnVisualPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((SizeMeter)d).UpdateVisuals();

    private void OnRulerSizeChanged(object sender, SizeChangedEventArgs e) => UpdateGeometry();

    private void UpdateVisuals()
    {
        // Muted takes precedence over Over while re-estimating.
        string tone = IsMuted ? "Muted" : IsOverLimit ? "Over" : "Normal";
        VisualStateManager.GoToState(this, tone, useTransitions: false);
        VisualStateManager.GoToState(this, IsCompact ? "Compact" : "Full", useTransitions: false);
        UpdateTickLabels();
        UpdateGeometry();
    }

    private void UpdateTickLabels()
    {
        double limitMb = LimitBytes / FileSizeFormatter.BytesPerMegabyte;
        TickLabel1.Text = FileSizeFormatter.FormatNumber(limitMb / 4);
        TickLabel2.Text = FileSizeFormatter.FormatNumber(limitMb / 2);
        TickLabel3.Text = FileSizeFormatter.FormatNumber(limitMb * 3 / 4);
        LimitLabel.Text = $"{FileSizeFormatter.FormatMegabytes(limitMb)} · giới hạn";
    }

    private void UpdateGeometry()
    {
        double ratio = LimitBytes > 0 ? Math.Clamp(SizeBytes / (LimitBytes * RulerSpan), 0, 1) : 0;
        Fill.Width = ratio * Ruler.ActualWidth;
        CompactFill.Width = ratio * CompactBar.ActualWidth;

        double width = Ruler.ActualWidth;
        if (width <= 0) return;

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

    private static void PlaceLabel(TextBlock label, double x, double rulerWidth)
    {
        // Measure explicitly because ActualWidth isn't updated yet right after Text changes.
        label.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        double labelWidth = label.DesiredSize.Width;
        Canvas.SetLeft(label, Math.Clamp(x - labelWidth / 2, 0, Math.Max(0, rulerWidth - labelWidth)));
    }
}
