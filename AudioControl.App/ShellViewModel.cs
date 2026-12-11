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
    private Screen currentScreen;
    private bool windowVisible;
    private bool saveFailed;

    public ShellViewModel(IPreferencesStore store, Action<AppTheme> applyTheme, IAudioDeviceMonitor monitor,
        IAudioEndpointControl control, IDefaultAudioDeviceControl defaultControl, IAudioSessionMonitor sessionMonitor,
        Action<string, Exception> report, Dispatcher dispatcher, IApplicationRouting? routing = null, IAudioDuplication? duplication = null,
        ProcessLoopbackCatalog? processCatalog = null, IMicrophoneCapture? microphone = null)
    {
        this.store = store;
        this.applyTheme = applyTheme;
        preferences = store.Load();
        applyTheme(preferences.Theme);
        var defaults = new DefaultAudioDevicesViewModel(defaultControl, monitor.Refresh, WindowsSoundSettings.Open, Translate, report);
        AudioDevices = new AudioDevicesViewModel(monitor, control, Translate, report, dispatcher, defaults);

        Mixer = new MixerViewModel(sessionMonitor, Translate, report, dispatcher, routing);
        AudioDevices.SnapshotChanged += Mixer.SetEndpoints;
        Duplication = new DuplicationViewModel(duplication, Translate, dispatcher, processCatalog);
        Mixer.InventoryChanged += Duplication.SetInventory;
        AudioDevices.SnapshotChanged += Duplication.SetEndpoints;
        Microphone = new MicrophoneViewModel(microphone, Translate, dispatcher);
        AudioDevices.SnapshotChanged += Microphone.SetEndpoints;
        OpenMicrophone = new UiCommand(() => Navigate(Screen.Microphone));
        OpenHome = new UiCommand(() => Navigate(Screen.Home));
        OpenMixer = new UiCommand(() => Navigate(Screen.Mixer));
        OpenDuplication = new UiCommand(() => Navigate(Screen.Duplication));
        OpenSettings = new UiCommand(() => Navigate(Screen.Settings));
        UseSpanish = new UiCommand(() => Save(preferences with { Language = AppLanguage.Spanish }));
        UseEnglish = new UiCommand(() => Save(preferences with { Language = AppLanguage.English }));
        UseLight = new UiCommand(() => Save(preferences with { Theme = AppTheme.Light }));
        UseDark = new UiCommand(() => Save(preferences with { Theme = AppTheme.Dark }));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public AudioDevicesViewModel AudioDevices { get; }
    public MixerViewModel Mixer { get; }
    public DuplicationViewModel Duplication { get; }
    public MicrophoneViewModel Microphone { get; }
    public ICommand OpenMicrophone { get; }
    public bool ShowMicrophone => currentScreen == Screen.Microphone;
    public string MicrophoneLabel => Translate("MicrophoneSection");
    public ICommand OpenHome { get; }
    public ICommand OpenDuplication { get; }
    public ICommand OpenMixer { get; }
    public ICommand OpenSettings { get; }
    public ICommand UseSpanish { get; }
    public ICommand UseEnglish { get; }
    public ICommand UseLight { get; }
    public ICommand UseDark { get; }
    public bool ShowHome => currentScreen == Screen.Home;
    public bool ShowMixer => currentScreen == Screen.Mixer;
    public bool ShowDuplication => currentScreen == Screen.Duplication;
    public bool ShowSettings => currentScreen == Screen.Settings;
    public string Home => Translate("Home");
    public string MixerLabel => Translate("Mixer");
    public string Settings => Translate("Settings");
    public string DuplicationLabel => Translate("Duplication");
    public string Heading => ShowMicrophone ? MicrophoneLabel : ShowMixer ? MixerLabel : ShowDuplication ? DuplicationLabel : ShowSettings ? Settings : Home;
    public string Description => Translate(currentScreen switch
    {
        Screen.Microphone => "MicrophoneDescription",
        Screen.Mixer => "MixerDescription",
        Screen.Duplication => "DuplicationDescription",
        Screen.Settings => "SettingsDescription",
        _ => "HomeDescription"
    });
    public string Language => Translate("Language");
    public string Theme => Translate("Theme");
    public string Light => Translate("Light");
    public string Dark => Translate("Dark");
    public string LanguageStatus => preferences.Language == AppLanguage.English ? "English" : "Español";
    public string ThemeStatus => preferences.Theme == AppTheme.Light ? Light : Dark;
    public string Error => saveFailed ? Translate("SaveError") : "";

    private string Translate(string key) => Strings.GetString(key,
        CultureInfo.GetCultureInfo(preferences.Language == AppLanguage.English ? "en" : "es")) ?? key;

    public void SetWindowVisible(bool visible)
    {
        windowVisible = visible;
        Mixer.SetVisible(windowVisible && ShowMixer);
    }

    private void Navigate(Screen screen)
    {
        currentScreen = screen;
        Mixer.SetVisible(windowVisible && ShowMixer);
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
                Mixer.UpdateLanguage();
                Duplication.UpdateLanguage();
                Microphone.UpdateLanguage();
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

    private enum Screen { Home, Mixer, Duplication, Microphone, Settings }
}
