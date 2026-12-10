using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Resources;
using System.Text.Json;
using System.Windows.Input;
using System.Windows.Threading;
using AudioControl.Core;

namespace AudioControl.App;

internal sealed class ShellViewModel : INotifyPropertyChanged
{
    private static readonly ResourceManager Strings = new("AudioControl.App.Resources.Strings", typeof(ShellViewModel).Assembly);
    private readonly IPreferencesStore store;
    private readonly Action<AppTheme> applyTheme;
    private UserPreferences preferences;
    private bool showSettings;
    private bool saveFailed;

    public ShellViewModel(IPreferencesStore store, Action<AppTheme> applyTheme, IAudioDeviceMonitor monitor,
        IAudioEndpointControl control, IDefaultAudioDeviceControl defaultControl, Action<string, Exception> report, Dispatcher dispatcher)
    {
        this.store = store;
        this.applyTheme = applyTheme;
        preferences = store.Load();
        applyTheme(preferences.Theme);
        var defaults = new DefaultAudioDevicesViewModel(defaultControl, monitor.Refresh, WindowsSoundSettings.Open, Translate, report);
        AudioDevices = new AudioDevicesViewModel(monitor, control, Translate, report, dispatcher, defaults);

        OpenHome = new UiCommand(() => Navigate(false));
        OpenSettings = new UiCommand(() => Navigate(true));
        UseSpanish = new UiCommand(() => Save(preferences with { Language = AppLanguage.Spanish }));
        UseEnglish = new UiCommand(() => Save(preferences with { Language = AppLanguage.English }));
        UseLight = new UiCommand(() => Save(preferences with { Theme = AppTheme.Light }));
        UseDark = new UiCommand(() => Save(preferences with { Theme = AppTheme.Dark }));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public AudioDevicesViewModel AudioDevices { get; }
    public ICommand OpenHome { get; }
    public ICommand OpenSettings { get; }
    public ICommand UseSpanish { get; }
    public ICommand UseEnglish { get; }
    public ICommand UseLight { get; }
    public ICommand UseDark { get; }
    public bool ShowSettings => showSettings;
    public string Home => Translate("Home");
    public string Settings => Translate("Settings");
    public string Heading => showSettings ? Settings : Home;
    public string Description => Translate(showSettings ? "SettingsDescription" : "HomeDescription");
    public string Language => Translate("Language");
    public string Theme => Translate("Theme");
    public string Light => Translate("Light");
    public string Dark => Translate("Dark");
    public string LanguageStatus => preferences.Language == AppLanguage.English ? "English" : "Español";
    public string ThemeStatus => preferences.Theme == AppTheme.Light ? Light : Dark;
    public string Error => saveFailed ? Translate("SaveError") : "";

    private string Translate(string key) => Strings.GetString(key,
        CultureInfo.GetCultureInfo(preferences.Language == AppLanguage.English ? "en" : "es")) ?? key;

    private void Navigate(bool settings)
    {
        showSettings = settings;
        Refresh();
    }

    private void Save(UserPreferences change)
    {
        try
        {
            store.Save(change);
            if (preferences.Theme != change.Theme)
                applyTheme(change.Theme);

            var languageChanged = preferences.Language != change.Language;
            preferences = change;
            if (languageChanged)
            {
                AudioDevices.UpdateLanguage();
                AudioDevices.Defaults?.UpdateLanguage();
            }
            saveFailed = false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            saveFailed = true;
        }

        Refresh();
    }

    private void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
}
