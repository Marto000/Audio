using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Resources;
using System.Text.Json;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Threading;
using AudioControl.Core;

namespace AudioControl.App;

internal sealed partial class ShellViewModel : INotifyPropertyChanged
{
    private static readonly ResourceManager Strings = new("AudioControl.App.Resources.Strings", typeof(ShellViewModel).Assembly);
    private readonly IPreferencesStore store;
    private readonly Action<AppTheme> applyTheme;
    private UserPreferences preferences;
    private Screen currentScreen;
    private bool windowVisible;
    private bool saveFailed;
    private readonly ISessionStartPolicy? sessionPolicy;
    private bool earNotice;
    public string EarGuardLabel => Translate("EarGuard");
    public string EarGuardHint => Translate("EarGuardHint");
    public string EarGuardNotice => earNotice ? Translate("EarGuardNotice") : "";
    public bool EarGuard
    {
        get => preferences.EarGuard;
        set
        {
            if (value == EarGuard || !Save(preferences with { EarGuard = value }))
                return;
            earNotice = value;
            PropertyChanged?.Invoke(this, new(nameof(EarGuardNotice)));
        }
    }

    private void ConfigureSessions() => sessionPolicy?.ConfigureNewSessions(EarGuard,
        new(preferences.VolumeLocked, preferences.MaximumVolume));
    private readonly Action<string, Exception> report;
    private IStartupRegistration? startup;
    private bool? startupEnabled;
    private bool startupFailed;
    private Action? hideToTray;

    public ShellViewModel(IPreferencesStore store, Action<AppTheme> applyTheme, IAudioDeviceMonitor monitor,
        IAudioEndpointControl control, IDefaultAudioDeviceControl defaultControl, IAudioSessionMonitor sessionMonitor,
        Action<string, Exception> report, Dispatcher dispatcher, IApplicationRouting? routing = null, IAudioDuplication? duplication = null,
        ProcessLoopbackCatalog? processCatalog = null, IMicrophoneCapture? microphone = null,
        Func<string, EndpointDiagnostics>? inspect = null)
    {
        this.store = store;
        this.report = report;
        this.applyTheme = applyTheme;
        preferences = store.Load();
        preferences = preferences with { MaximumVolume = Math.Clamp(preferences.MaximumVolume, 0, 100) };
        Personalization = new PersonalizationViewModel(preferences.Items ?? [],
            items => Save(preferences with { Items = items }), Translate) { Professional = Professional };
        VolumePolicy ReadPolicy() => new(preferences.VolumeLocked, preferences.MaximumVolume);
        sessionPolicy = sessionMonitor as ISessionStartPolicy;
        ConfigureSessions();
        GamingShortcut = preferences.GamingShortcut ?? "";
        GamingStandalone = preferences.GamingStandalone;
        var hotkeys = preferences.AudioHotkeys ?? new();
        OutputUpKey = hotkeys.OutputUp ?? "";
        OutputDownKey = hotkeys.OutputDown ?? "";
        OutputMuteKey = hotkeys.OutputMute ?? "";
        InputUpKey = hotkeys.InputUp ?? "";
        InputDownKey = hotkeys.InputDown ?? "";
        InputMuteKey = hotkeys.InputMute ?? "";
        OpenGamingWindow = new UiCommand(() => GamingRequested?.Invoke(true, false));
        SaveGaming = new UiCommand(SaveGamingSettings);
        GamingPosition = (int)Corner;
        GamingOpacity = Math.Clamp(preferences.GamingOpacity, 45, 100);
        applyTheme(preferences.Theme);
        var defaults = new DefaultAudioDevicesViewModel(defaultControl, monitor.Refresh, WindowsSoundSettings.Open, Translate, report);
        AudioDevices = new AudioDevicesViewModel(monitor, control, Translate, report, dispatcher, defaults,
            personalization: Personalization, volumePolicy: ReadPolicy);

        Mixer = new MixerViewModel(sessionMonitor, Translate, report, dispatcher, routing,
            personalization: Personalization, volumePolicy: ReadPolicy);
        Mixer.PeaksChanged += AudioDevices.SetPeaks;
        AudioDevices.SnapshotChanged += Mixer.SetEndpoints;
        Duplication = new DuplicationViewModel(duplication, Translate, dispatcher, processCatalog, volumePolicy: ReadPolicy);
        Microphone = new MicrophoneViewModel(microphone, Translate, dispatcher, preferences.VirtualMicrophoneDetails,
            value => Save(preferences with { VirtualMicrophoneDetails = value }));
        AudioDevices.SetDeveloper(Developer);
        Microphone.Developer = Developer;
        if (ShowExperimentalTools)
        {
            Mixer.InventoryChanged += Duplication.SetInventory;
            void UpdateTools(AudioDeviceSnapshot snapshot)
            {
                var display = Personalization.WithAliases(snapshot);
                Duplication.SetEndpoints(display);
                Microphone.SetEndpoints(display);
            }
            AudioDevices.SnapshotChanged += UpdateTools;
            Personalization.AppearanceChanged += () =>
            {
                if (AudioDevices.Snapshot is { } current)
                    UpdateTools(current);
                Diagnostics?.Clear();
            };
        }
        void SyncToolNavigation(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName is nameof(Microphone.ShowActivity) or nameof(Microphone.ValidationEnabled))
                PropertyChanged?.Invoke(this, new(nameof(ShowAdvancedTools)));
            if (args.PropertyName == nameof(Duplication.ValidationEnabled))
                PropertyChanged?.Invoke(this, new(nameof(ValidationStatus)));
            if (args.PropertyName == nameof(Duplication.IsActive))
                PropertyChanged?.Invoke(this, new(nameof(ShowDuplicationActivity)));
        }
        Microphone.PropertyChanged += SyncToolNavigation;
        Duplication.PropertyChanged += SyncToolNavigation;
        OpenMicrophone = new UiCommand(() => Navigate(Screen.Microphone), () => ShowExperimentalTools);
        OpenHome = new UiCommand(() => Navigate(Screen.Home));
        OpenMixer = new UiCommand(() => Navigate(Screen.Mixer));
        OpenDuplication = new UiCommand(() => Navigate(Screen.Duplication), () => ShowExperimentalTools);
        OpenSettings = new UiCommand(() => Navigate(Screen.Settings));
        OpenProfiles = new UiCommand(() =>
        {
            if (Ultra || Compact)
                SetFormat(WindowFormat.Full);
            Navigate(Screen.Profiles);
        });
        Profiles = new ProfileViewModel(preferences.Profiles, new AudioProfileService(control, defaultControl, report, volumePolicy: ReadPolicy),
            entries => Save(preferences with { Profiles = entries }), Translate, ShowExperimentalTools ? Microphone : null);
        AudioDevices.SnapshotChanged += Profiles.SetSnapshot;
        if (routing is not null || Microphone.ShowVirtualMicrophone)
        {
            var activity = Mixer.RoutingActivity;
            Microphone.SimulationBlocked = () => Duplication.IsActive || Profiles.Busy || defaults.Busy || activity.Writing;
            void UpdateRouting()
            {
                var virtualActive = Microphone.VirtualActive;
                activity.Update(Duplication.IsActive, Profiles.Busy, virtualActive);
                Duplication.SetRoutingBusy(activity.Writing || virtualActive);
                Profiles.SetRoutingBusy(activity.Writing || virtualActive);
                defaults.SetVirtualBusy(virtualActive);
                Microphone.UpdateSimulationAvailability();
            }
            Duplication.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(Duplication.IsActive))
                    UpdateRouting();
            };
            Profiles.PropertyChanged += (_, _) => UpdateRouting();
            Microphone.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(Microphone.VirtualActive))
                    UpdateRouting();
            };
            defaults.PropertyChanged += (_, _) => Microphone.UpdateSimulationAvailability();
            activity.Changed += UpdateRouting;
            UpdateRouting();
        }
        Personalization.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(Personalization.Search))
            {
                UpdateMeters();
                Refresh();
                Navigated?.Invoke();
            }
        };
        Diagnostics = new DiagnosticsViewModel(Translate, inspect, () => AudioDevices.Snapshot is { } current ? Personalization.WithAliases(current) : null, () => Mixer.Inventory,
            () => Mixer.Peaks, Duplication, Microphone, () => ShowExperimentalTools, () => Developer);
        UseBasic = new UiCommand(() => SelectMode(false, false));
        UseProfessional = new UiCommand(() => SelectMode(true, false));
        UseDeveloper = new UiCommand(() => SelectMode(false, true));
        OpenDiagnostics = new UiCommand(() =>
        {
            Navigate(Screen.Diagnostics);
            Diagnostics.Refresh.Execute(null);
        }, () => Developer);
        ClearSearch = new UiCommand(() => Personalization.Search = "");
        FullMode = new UiCommand(() => SetFormat(WindowFormat.Full));
        CompactMode = new UiCommand(() => SetFormat(WindowFormat.Compact));
        UltraMode = new UiCommand(() => SetFormat(WindowFormat.Ultra));
        ResetAppearance = new UiCommand(ResetVisualSettings);
        UseAutomatic = new UiCommand(() => Save(preferences with { Theme = AppTheme.Automatic }));
        ToggleSidebar = new UiCommand(() => Save(preferences with { SidebarCollapsed = SidebarExpanded }));
        ToggleStartup = new UiCommand(ChangeStartup);
        HideToTray = new UiCommand(() => hideToTray?.Invoke());
        UseSpanish = new UiCommand(() => Save(preferences with { Language = AppLanguage.Spanish }));
        UseEnglish = new UiCommand(() => Save(preferences with { Language = AppLanguage.English }));
        UseLight = new UiCommand(() => Save(preferences with { Theme = AppTheme.Light }));
        UseDark = new UiCommand(() => Save(preferences with { Theme = AppTheme.Dark }));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action? Navigated;

    public AudioDevicesViewModel AudioDevices { get; }
    public MixerViewModel Mixer { get; }
    public DuplicationViewModel Duplication { get; }
    public MicrophoneViewModel Microphone { get; }
    public ProfileViewModel Profiles { get; }
    public DiagnosticsViewModel Diagnostics { get; }
    public UiCommand OpenDiagnostics { get; }
    public bool ShowDiagnostics => Developer && !Searching && currentScreen == Screen.Diagnostics;
    public string MainDevices => Translate("MainDevices");
    public string DesktopLabel => Translate("ShellDesktop");
    public string ProfileEditorLabel => Translate("ShellProfileEditor");
    public string RecoveryHint => Translate("ShellRecovery");
    public string DiagnosticsLabel => Translate("DiagnosticsLabel");
    public bool ShowAdvancedTools => ShowExperimentalTools && (Professional || Microphone.ValidationEnabled || Microphone.ShowActivity);
    public bool ShowDuplicationTool => ShowExperimentalTools && (Professional || Duplication.ValidationEnabled);
    public bool ShowDuplicationActivity => ShowExperimentalTools && Duplication.IsActive;
    public ICommand ClearSearch { get; }
    public bool CanEditLimit => !VolumeLocked;
    public ICommand OpenProfiles { get; }
    public ICommand ToggleStartup { get; }
    public ICommand HideToTray { get; }
    public bool CanHideToTray => hideToTray is not null;
    public bool ShowProfiles => !Searching && currentScreen == Screen.Profiles;
    public string ProfilesLabel => Translate("Profiles");
    public string TrayHideLabel => Translate("TrayHide");
    public string TrayShowLabel => Translate("TrayShow");
    public string TrayExitLabel => Translate("TrayExit");
    public bool ShowStartup => startup is not null;
    public string StartupLabel => Translate("Startup");
    public string StartupAction => Translate(startupEnabled == true ? "StartupDisable" : "StartupEnable");
    public bool CanToggleStartup => startupEnabled.HasValue;
    public string StartupStatus => Translate(startupFailed || startupEnabled is null ? "StartupError" :
        startupEnabled.Value ? "StartupOn" : "StartupOff");
    public ICommand OpenMicrophone { get; }
    public bool ValidationBuild => App.ValidationDistribution;
    public string ValidationHelp => Translate("ValidationHelp");
    public string ValidationTitle => Translate("ValidationTitle");
    public string ValidationGuide => Translate("ValidationGuide");
    public string ValidationStatus => string.Format(Translate("ValidationStatus"),
        Translate(Mixer.RoutingEnabled ? "ValidationOn" : "ValidationOff"),
        Translate(Duplication.ValidationEnabled ? "ValidationOn" : "ValidationOff"),
        Translate(Microphone.ValidationEnabled ? "ValidationOn" : "ValidationOff"));
    public bool ShowExperimentalTools => !App.PublicDistribution;
    public bool ShowMicrophone => !Searching && ShowExperimentalTools && currentScreen == Screen.Microphone;
    public string MicrophoneLabel => Translate("MicrophoneSection");
    public ICommand OpenHome { get; }
    public ICommand OpenDuplication { get; }
    public ICommand OpenMixer { get; }
    public ICommand OpenSettings { get; }
    public ICommand UseSpanish { get; }
    public ICommand UseEnglish { get; }
    public ICommand UseLight { get; }
    public ICommand UseDark { get; }
    public bool HomeSelected => !Searching && ShowHome;
    public bool MixerSelected => !Searching && ShowMixer;
    public bool ShowHome => Searching || currentScreen == Screen.Home;
    public bool ShowMixer => Searching || currentScreen == Screen.Mixer;
    public bool ShowDuplication => !Searching && ShowExperimentalTools && currentScreen == Screen.Duplication;
    public bool ShowSettings => !Searching && currentScreen == Screen.Settings;
    public string Home => Translate("Home");
    public string MixerLabel => Translate("Mixer");
    public string Settings => Translate("Settings");
    public string DuplicationLabel => Translate("Duplication");
    public string Heading => Searching ? Personalization.SearchLabel : ShowDiagnostics ? DiagnosticsLabel : ShowProfiles ? ProfilesLabel : ShowMicrophone ? MicrophoneLabel : ShowMixer ? MixerLabel : ShowDuplication ? DuplicationLabel : ShowSettings ? Settings : Home;
    public string Description => Translate(currentScreen switch
    {
        Screen.Diagnostics => "DiagnosticsHint",
        Screen.Microphone => "MicrophoneDescription",
        Screen.Mixer => "MixerDescription",
        Screen.Duplication => "DuplicationDescription",
        Screen.Settings => "SettingsDescription",
        Screen.Profiles => "ProfilesDescription",
        _ => "HomeDescription"
    });
    public XmlLanguage ContentLanguage => XmlLanguage.GetLanguage(
        preferences.Language == AppLanguage.English ? "en-US" : "es-ES");
    public string Language => Translate("Language");
    public string Theme => Translate("Theme");
    public string Light => Translate("Light");
    public string Dark => Translate("Dark");
    public string SpanishName => Translate("SpanishName");
    public string EnglishName => Translate("EnglishName");
    public string LanguageStatus => preferences.Language == AppLanguage.English ? EnglishName : SpanishName;
    public string ThemeStatus => preferences.Theme == AppTheme.Light ? Light : preferences.Theme == AppTheme.Dark ? Dark : Automatic;
    public string Error => saveFailed ? Translate("SaveError") : "";

    private static readonly ResourceManager ItemStrings = new("AudioControl.App.Resources.Items", typeof(ShellViewModel).Assembly);

    internal string Translate(string key)
    {
        var culture = CultureInfo.GetCultureInfo(preferences.Language == AppLanguage.English ? "en" : "es");
        return Strings.GetString(key, culture) ?? ItemStrings.GetString(key, culture) ?? key;
    }

    public void SetWindowVisible(bool visible)
    {
        windowVisible = visible;
        UpdateMeters();
    }

    private void Navigate(Screen screen)
    {
        if (currentScreen == Screen.Diagnostics && screen != Screen.Diagnostics)
            Diagnostics.Clear();
        Personalization.Search = "";
        currentScreen = screen;
        earNotice = false;
        UpdateMeters();
        Refresh();
        Navigated?.Invoke();
    }

    public void AttachDesktop(IStartupRegistration platform, Action? hide)
    {
        startup = platform;
        hideToTray = hide;
        ReadStartup();
    }

    public void SetTray(Action? hide)
    {
        hideToTray = hide;
        Refresh();
    }

    private void ChangeStartup()
    {
        if (startup is null || startupEnabled is not bool enabled)
            return;
        try
        {
            startup.SetEnabled(!enabled);
            ReadStartup();
        }
        catch (Exception error) when (IsStartupFailure(error))
        {
            report("startup.write", error);
            ReadStartup(writeFailed: true);
        }
    }

    private void ReadStartup(bool writeFailed = false)
    {
        try
        {
            startupEnabled = startup!.IsEnabled();
            startupFailed = writeFailed;
        }
        catch (Exception error) when (IsStartupFailure(error))
        {
            report("startup.read", error);
            startupEnabled = null;
            startupFailed = true;
        }
        Refresh();
    }

    private static bool IsStartupFailure(Exception error) =>
        error is IOException or UnauthorizedAccessException or System.Security.SecurityException or InvalidOperationException;

    private bool Save(UserPreferences change)
    {
        if (resetCommitted)
            return false; // In particular, do not persist the old placement during Closing.

        try
        {
            store.Save(change);
            if (preferences.Theme != change.Theme)
                applyTheme(change.Theme);

            var languageChanged = preferences.Language != change.Language;
            var modeChanged = preferences.Developer != change.Developer;
            var policyChanged = preferences.VolumeLocked != change.VolumeLocked || preferences.MaximumVolume != change.MaximumVolume;
            var guardChanged = preferences.EarGuard != change.EarGuard;
            preferences = change;
            if (guardChanged || policyChanged)
                ConfigureSessions();
            if (modeChanged)
            {
                AudioDevices.SetDeveloper(Developer);
                Microphone.Developer = Developer;
            }
            Personalization.Professional = Professional;
            if (modeChanged)
                OpenDiagnostics.UpdateAvailability();
            if (modeChanged || languageChanged)
                Diagnostics.Clear();
            if (policyChanged)
            {
                AudioDevices.RefreshVolumePolicy();
                Mixer.RefreshVolumePolicy();
                Duplication.RefreshVolumePolicy();
            }
            if (languageChanged)
            {
                Personalization.UpdateLanguage();
                AudioDevices.UpdateLanguage();
                AudioDevices.Defaults?.UpdateLanguage();
                Mixer.UpdateLanguage();
                Duplication.UpdateLanguage();
                Microphone.UpdateLanguage();
                Profiles.UpdateLanguage();
            }
            saveFailed = false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            saveFailed = true;
        }

        Refresh();
        return !saveFailed;
    }

    private void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));

    private enum Screen { Home, Mixer, Duplication, Microphone, Settings, Profiles, Diagnostics }
}
