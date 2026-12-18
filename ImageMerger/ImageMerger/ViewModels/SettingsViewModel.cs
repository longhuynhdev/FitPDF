using ImageMerger.Helpers;
using ImageMerger.Services;
using Microsoft.Windows.AppLifecycle;

namespace ImageMerger.ViewModels;

/// <summary>One instance per Settings dialog, so a closed dialog's bindings never see later changes.</summary>
public sealed partial class SettingsViewModel : BindableBase
{
    private readonly SettingsService _settings;
    private readonly Action<AppTheme> _applyTheme;
    // x:Uid strings are resolved when views load, so a language change only shows after a restart.
    private readonly string _activeLanguage;

    public SettingsViewModel(SettingsService settings, string activeLanguage, Action<AppTheme> applyTheme)
    {
        _settings = settings;
        _applyTheme = applyTheme;
        _activeLanguage = activeLanguage;

        // Order matches AppTheme enum values.
        ThemeChoices = (ChoiceViewModel[])
        [
            new ChoiceViewModel((int)AppTheme.System, Localizer.Get("Settings_ThemeSystem"), OnThemeChosen),
            new ChoiceViewModel((int)AppTheme.Light, Localizer.Get("Settings_ThemeLight"), OnThemeChosen),
            new ChoiceViewModel((int)AppTheme.Dark, Localizer.Get("Settings_ThemeDark"), OnThemeChosen),
        ];
        ThemeChoices[(int)settings.Theme].SetSelected(true);

        // Each language is named in itself, so a user who picked the wrong one can still find their own.
        LanguageChoices = (ChoiceViewModel[])
        [
            new ChoiceViewModel(0, "Tiếng Việt", OnLanguageChosen),
            new ChoiceViewModel(1, "English", OnLanguageChosen),
        ];
        LanguageChoices[IndexOf(settings.Language)].SetSelected(true);

        RestartCommand = new RelayCommand(() => AppInstance.Restart(""));
    }

    public IReadOnlyList<ChoiceViewModel> ThemeChoices { get; }

    public IReadOnlyList<ChoiceViewModel> LanguageChoices { get; }

    public bool IsRestartNeeded => _settings.Language != _activeLanguage;

    public RelayCommand RestartCommand { get; }

    public bool AskToSendCrashLogs
    {
        get => _settings.AskToSendCrashLogs;
        set
        {
            if (_settings.AskToSendCrashLogs == value) return;
            _settings.AskToSendCrashLogs = value;
            OnPropertyChanged();
        }
    }

    public string VersionText => Localizer.Format("Settings_Version", App.Version);

    private void OnThemeChosen(ChoiceViewModel choice)
    {
        foreach (ChoiceViewModel c in ThemeChoices) c.SetSelected(c == choice);
        _settings.Theme = (AppTheme)choice.Index;
        _applyTheme(_settings.Theme);
    }

    private void OnLanguageChosen(ChoiceViewModel choice)
    {
        foreach (ChoiceViewModel c in LanguageChoices) c.SetSelected(c == choice);
        _settings.Language = AppLanguage.Supported[choice.Index];
        OnPropertyChanged(nameof(IsRestartNeeded));
    }

    private static int IndexOf(string language) => Math.Max(0, AppLanguage.Supported.ToList().IndexOf(language));
}
