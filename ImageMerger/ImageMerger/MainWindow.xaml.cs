using System.Runtime.InteropServices;
using ImageMerger.Helpers;
using ImageMerger.Services;
using ImageMerger.Services.Compression;
using ImageMerger.Services.Diagnostics;
using ImageMerger.Services.Export;
using ImageMerger.Services.PhoneReceive;
using ImageMerger.ViewModels;
using ImageMerger.Views;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.Storage;

namespace ImageMerger;

/// <summary>
/// Main window and composition root (owns <c>AppWindow.Id</c> required by pickers).
/// </summary>
public sealed partial class MainWindow : Window
{
    private const int DefaultWidthDip = 1280;
    private const int DefaultHeightDip = 800;
    private const int MinWidthDip = 900;
    private const int MinHeightDip = 600;

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hWnd);

    private readonly SettingsService _settings;
    // Applied by App at startup; it stays in effect until a restart even if the setting changes.
    private readonly string _activeLanguage;

    public MainWindow(SettingsService settings)
    {
        _settings = settings;
        _activeLanguage = settings.Language;
        var reportClient = new ReportClient(App.Version);
        // Before InitializeComponent: the notices bind to them.
        Feedback = new FeedbackViewModel(reportClient);
        CrashPrompt = new CrashPromptViewModel(settings, reportClient, ErrorLog.LogDirectory);
        InitializeComponent();
        // Window is not a DependencyObject, so x:Uid can't set its title.
        Title = Localizer.Get("AppDisplayName");

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        ApplyTheme(settings.Theme);

        AppWindow.SetIcon("Assets/AppIcon.ico");
        ResizeAndCenter();

        // Clear any leftover temp files from a prior crashed session.
        var receivedFiles = new ReceivedFileStore(Path.Combine(ApplicationData.Current.TemporaryFolder.Path, "PhoneReceive"));
        receivedFiles.Clear();

        var viewModel = new MainViewModel(
            new FilePickerService(AppWindow.Id),
            new ThumbnailService(),
            new PdfThumbnailService(),
            new PdfExporter(),
            new SampleSizeEstimator(),
            new PhoneReceiveServer(receivedFiles) { PageLanguage = AppLanguage.ToPageLanguage(settings.Language) },
            receivedFiles,
            new ClipboardImageService(receivedFiles),
            reportClient,
            settings);
        RootFrame.Navigate(typeof(MainPage), viewModel);

        Closed += (_, _) => viewModel.CleanupOnExit();
    }

    private void ApplyTheme(AppTheme theme)
    {
        RootGrid.RequestedTheme = theme switch
        {
            AppTheme.Light => ElementTheme.Light,
            AppTheme.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
        // Caption buttons are drawn by the system and don't follow RequestedTheme.
        AppWindow.TitleBar.PreferredTheme = theme switch
        {
            AppTheme.Light => TitleBarTheme.Light,
            AppTheme.Dark => TitleBarTheme.Dark,
            _ => TitleBarTheme.UseDefaultAppMode,
        };
    }

    // Dialogs live in the popup layer and don't inherit RootGrid's theme, so an open one (Settings) follows here.
    private void OnRootThemeChanged(FrameworkElement sender, object args)
    {
        if (sender.XamlRoot is not XamlRoot root) return;

        foreach (Popup popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(root))
        {
            if (popup.Child is ContentDialog dialog) dialog.RequestedTheme = sender.ActualTheme;
        }
    }

    // A new view model per opening: a closed dialog's bindings stay subscribed to it until GC.
    private async void OnSettingsClick(object sender, RoutedEventArgs e)
    {
        if (IsDialogOpen()) return;

        var dialog = new SettingsDialog(new SettingsViewModel(_settings, _activeLanguage, ApplyTheme))
        {
            XamlRoot = Content.XamlRoot,
            RequestedTheme = RootGrid.ActualTheme,
        };
        await dialog.ShowAsync();
    }

    public FeedbackViewModel Feedback { get; }

    private async void OnFeedbackClick(object sender, RoutedEventArgs e)
    {
        if (IsDialogOpen()) return;

        var dialog = new FeedbackDialog(Feedback)
        {
            XamlRoot = Content.XamlRoot,
            RequestedTheme = RootGrid.ActualTheme,
        };
        await dialog.ShowAsync();
    }

    public CrashPromptViewModel CrashPrompt { get; }

    private async void OnCrashReviewClick(object sender, RoutedEventArgs e)
    {
        if (IsDialogOpen()) return;

        ErrorReportViewModel report = CrashPrompt.CreateReport();
        var dialog = new ErrorReportDialog(report)
        {
            XamlRoot = Content.XamlRoot,
            RequestedTheme = RootGrid.ActualTheme,
        };
        await dialog.ShowAsync();
        CrashPrompt.OnReportClosed(report);
    }

    // ShowAsync throws while another ContentDialog is open, and the title bar buttons are not
    // guaranteed to be covered by a dialog opened from the page.
    private bool IsDialogOpen() =>
        VisualTreeHelper.GetOpenPopupsForXamlRoot(Content.XamlRoot).Any(popup => popup.Child is ContentDialog);

    private void ResizeAndCenter()
    {
        // AppWindow operates in physical pixels, so scale DIPs by window DPI.
        IntPtr hwnd = Win32Interop.GetWindowFromWindowId(AppWindow.Id);
        double scale = GetDpiForWindow(hwnd) / 96.0;

        RectInt32 workArea = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;

        int width = Math.Min((int)(DefaultWidthDip * scale), workArea.Width);
        int height = Math.Min((int)(DefaultHeightDip * scale), workArea.Height);
        int x = workArea.X + (workArea.Width - width) / 2;
        int y = workArea.Y + (workArea.Height - height) / 2;

        AppWindow.MoveAndResize(new RectInt32(x, y, width, height));

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = (int)(MinWidthDip * scale);
            presenter.PreferredMinimumHeight = (int)(MinHeightDip * scale);
        }
    }
}
