using ImageMerger.Services;
using ImageMerger.Services.Diagnostics;
using Microsoft.UI.Xaml;
using Windows.ApplicationModel;
using Windows.Storage;

namespace ImageMerger;

public partial class App : Application
{
    private readonly SettingsService _settings = new();
    private Window? _window;

    public App()
    {
        // Before InitializeComponent, so failures while loading App.xaml resources are logged too.
        InitializeErrorLog();
        // The language must be set before the first resource lookup, which App.xaml already triggers.
        AppLanguage.Apply(_settings.Language);
        InitializeComponent();
    }

    public static string Version { get; } = FormatVersion(Package.Current.Id.Version);

    protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        _window = new MainWindow(_settings);
        _window.Activate();

        // Warm up ImageMagick after the window is visible; image code also calls Initialize, so no race.
        _ = Task.Run(MagickSetup.Initialize);
    }

    private static string FormatVersion(PackageVersion version) =>
        $"{version.Major}.{version.Minor}.{version.Build}.{version.Revision}";

    private void InitializeErrorLog()
    {
        ErrorLog.Initialize(Path.Combine(ApplicationData.Current.LocalFolder.Path, "ErrorLogs"), Version);

        // Log only, never set Handled: after an unknown failure the app state may be inconsistent,
        // and carrying on could write a broken PDF that the user then submits.
        // The XAML message can carry details lost when the exception crosses the WinRT boundary.
        UnhandledException += (_, e) => ErrorLog.Write(e.Exception, $"UI thread: {e.Message}", isFatal: true);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception exception)
            {
                ErrorLog.Write(exception, "Background thread", isFatal: e.IsTerminating);
            }
        };
        // Faulted fire-and-forget tasks don't end the process, they just stop that work silently.
        TaskScheduler.UnobservedTaskException += (_, e) =>
            ErrorLog.Write(e.Exception, "Unobserved task", isFatal: false);
    }
}
