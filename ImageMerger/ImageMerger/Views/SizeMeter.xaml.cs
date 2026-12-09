using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ImageMerger.Views;

/// <summary>Displays file size against a 0-120% limit bar.</summary>
public sealed partial class SizeMeter : UserControl
{
    private const double BarSpan = 1.2;

    public SizeMeter()
    {
        InitializeComponent();
        Loaded += (_, _) => UpdateVisuals();
    }

    public static readonly DependencyProperty CaptionProperty =
        DependencyProperty.Register(nameof(Caption), typeof(string), typeof(SizeMeter), new PropertyMetadata(""));

    public string Caption
    {
        get => (string)GetValue(CaptionProperty);
        set => SetValue(CaptionProperty, value);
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

    public static readonly DependencyProperty FooterProperty =
        DependencyProperty.Register(nameof(Footer), typeof(object), typeof(SizeMeter), new PropertyMetadata(null));

    public object? Footer
    {
        get => GetValue(FooterProperty);
        set => SetValue(FooterProperty, value);
    }

    private static void OnVisualPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((SizeMeter)d).UpdateVisuals();

    private void OnBarSizeChanged(object sender, SizeChangedEventArgs e) => UpdateFill();

    private Visibility VisibleIfNotEmpty(string text) =>
        string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;

    private void UpdateVisuals()
    {
        // Muted takes precedence over Over while re-estimating.
        string tone = IsMuted ? "Muted" : IsOverLimit ? "Over" : "Normal";
        VisualStateManager.GoToState(this, tone, useTransitions: false);
        UpdateFill();
    }

    private void UpdateFill()
    {
        double ratio = LimitBytes > 0 ? Math.Clamp(SizeBytes / (LimitBytes * BarSpan), 0, 1) : 0;
        Fill.Width = ratio * Bar.ActualWidth;
    }
}
