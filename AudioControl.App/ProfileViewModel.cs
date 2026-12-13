using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using AudioControl.Core;

namespace AudioControl.App;

internal sealed class ProfileViewModel : INotifyPropertyChanged
{
    private readonly AudioProfileService service;
    private readonly Func<AudioProfile[], bool> save;
    private readonly Func<string, string> translate;
    private readonly Dictionary<Guid, ProfileShortcut> registered = [];
    private readonly CancellationTokenSource lifetime = new();
    private readonly UiCommand[] commands;
    private readonly MicrophoneViewModel? microphone;
    private IProfileShortcuts? shortcuts;
    private AudioDeviceSnapshot? snapshot;
    private AudioProfile? selected;
    private string status = "";
    private object[] statusValues = [];
    private Task? pending;

    public ProfileViewModel(AudioProfile[]? profiles, AudioProfileService service, Func<AudioProfile[], bool> save,
        Func<string, string> translate, MicrophoneViewModel? microphone = null)
    {
        this.microphone = microphone;
        this.service = service;
        this.save = save;
        this.translate = translate;
        var ids = new HashSet<Guid>();
        Profiles = new((profiles ?? []).Where(profile => profile is not null && ids.Add(profile.Id)));
        Capture = new UiCommand(Create, () => !Busy && snapshot is not null);
        Update = new UiCommand(Replace, () => !Busy && snapshot is not null && Selected?.Version == 1);
        Remove = new UiCommand(Delete, () => !Busy && Selected is not null);
        Apply = new UiCommand(() => StartApply(Selected!.Id), () => !Busy && !routingBusy && snapshot is not null && CompatibleSelection);
        SaveShortcut = new UiCommand(AssignShortcut, () => !Busy && shortcuts is not null && CompatibleSelection);
        SaveProcessing = new UiCommand(() => SaveEffects(microphone!.Settings), () => CanEditProcessing);
        ClearProcessing = new UiCommand(() => SaveEffects(null), () => CanEditProcessing && Selected?.Microphone is not null);
        LoadProcessing = new UiCommand(() =>
        {
            microphone!.LoadProcessing(Selected!.Microphone!);
            SetStatus("MicrophoneProfileLoaded");
        }, () => CanEditProcessing && Selected?.Microphone is not null);
        commands = [Capture, Update, Remove, Apply, SaveShortcut, SaveProcessing, LoadProcessing, ClearProcessing];
        if (microphone is not null)
            microphone.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(microphone.CanProcess))
                    Refresh();
            };
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public ObservableCollection<AudioProfile> Profiles { get; }
    public UiCommand Capture { get; }
    public UiCommand Update { get; }
    public UiCommand Remove { get; }
    public UiCommand Apply { get; }
    public UiCommand SaveShortcut { get; }
    public UiCommand SaveProcessing { get; }
    public UiCommand LoadProcessing { get; }
    public UiCommand ClearProcessing { get; }
    public bool ShowProcessing => microphone?.CanProcess == true;
    private bool CanEditProcessing => ShowProcessing && !Busy && CompatibleSelection;
    public string ProcessingHint => translate("MicrophoneProfileHint");
    public string SaveProcessingLabel => translate("MicrophoneProfileSave");
    public string LoadProcessingLabel => translate("MicrophoneProfileLoad");
    public string ClearProcessingLabel => translate("MicrophoneProfileClear");

    private void SaveEffects(MicrophoneProcessingSettings? settings)
    {
        var draft = (Name, Shortcut, IncludeRoles);
        if (!Persist(Selected! with { Microphone = settings?.Normalize() }))
            return;
        (Name, Shortcut, IncludeRoles) = draft;
        SetStatus(settings is null ? "MicrophoneProfileRemoved" : "MicrophoneProfileSaved");
    }

    public string Name { get; set; } = "";
    public string Shortcut { get; set; } = "";
    public bool IncludeRoles { get; set; }
    public bool Busy { get; private set; }
    private bool CompatibleSelection => Selected is not null && AudioProfileService.IsCompatible(Selected);

    public AudioProfile? Selected
    {
        get => selected;
        set
        {
            if (ReferenceEquals(selected, value))
                return;
            selected = value;
            Name = value?.Name ?? "";
            Shortcut = value?.Shortcut ?? "";
            IncludeRoles = value?.Endpoints?.Any(endpoint => endpoint?.Roles is not (null or AudioDeviceRoles.None)) ?? false;
            Refresh();
        }
    }

    public string NameLabel => translate("ProfileName");
    public string CaptureLabel => translate("ProfileCapture");
    public string UpdateLabel => translate("ProfileUpdate");
    public string RemoveLabel => translate("ProfileRemove");
    public string ApplyLabel => translate("ProfileApply");
    public string OptionsLabel => translate("ProfileOptions");
    public string RolesLabel => translate("ProfileRoles");
    public string ShortcutLabel => translate("ProfileShortcut");
    public string SaveShortcutLabel => translate("ProfileSaveShortcut");
    public string ListLabel => translate("Profiles");
    public string Status => !string.IsNullOrEmpty(status)
        ? string.Format(CultureInfo.CurrentCulture, translate(status), statusValues) : "";
    public string SelectionStatus => Profiles.Count == 0 ? translate("ProfilesEmpty") :
        Selected is null ? translate("ProfilesSelect") : !CompatibleSelection ? translate("ProfileIncompatible") :
        !string.IsNullOrWhiteSpace(Selected.Shortcut) && !registered.ContainsKey(Selected.Id)
            ? translate("ProfileShortcutConflict") : "";

    public void SetSnapshot(AudioDeviceSnapshot current)
    {
        snapshot = current;
        foreach (var command in commands)
            command.UpdateAvailability();
    }

    public void AttachShortcuts(IProfileShortcuts platform)
    {
        shortcuts = platform;
        foreach (var profile in Profiles)
        {
            if (AudioProfileService.IsCompatible(profile) && profile.Shortcut is not null &&
                ProfileShortcut.TryParse(profile.Shortcut, out var gesture) && platform.Register(profile.Id, gesture))
                registered.Add(profile.Id, gesture);
        }
        Refresh();
    }

    private bool routingBusy;
    internal void SetRoutingBusy(bool value)
    {
        if (routingBusy == value)
            return;
        routingBusy = value;
        Apply.UpdateAvailability();
    }

    public void StartApply(Guid id)
    {
        if (Busy || lifetime.IsCancellationRequested)
            return;
        if (routingBusy)
        {
            SetStatus("RoutingPending");
            return;
        }
        var profile = Profiles.FirstOrDefault(item => item.Id == id);
        if (profile is null || !AudioProfileService.IsCompatible(profile))
        {
            SetStatus("ProfileIncompatible");
            return;
        }
        if (snapshot is null || snapshot.Issues.HasFlag(AudioReadIssues.Unavailable))
        {
            SetStatus("ProfileNoDevices");
            return;
        }

        pending = ApplyAsync(profile, snapshot);
    }

    public async Task CloseAsync()
    {
        lifetime.Cancel();
        if (pending is not null)
            await pending;
        lifetime.Dispose();
    }

    private async Task ApplyAsync(AudioProfile profile, AudioDeviceSnapshot current)
    {
        Busy = true;
        SetStatus("ProfileApplying", profile.Name);
        try
        {
            var result = await service.ApplyAsync(profile, current, lifetime.Token);
            SetStatus("ProfileResult", profile.Name, result.Applied, result.Unavailable, result.Failed);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        finally
        {
            Busy = false;
            Refresh();
        }
    }

    private void Create() => CaptureCurrent(null);
    private void Replace() => CaptureCurrent(Selected);

    private void CaptureCurrent(AudioProfile? existing)
    {
        var name = Name.Trim();
        if (name.Length is 0 or > 64 ||
            Profiles.Any(profile => profile.Id != existing?.Id && StringComparer.CurrentCultureIgnoreCase.Equals(profile.Name, name)))
        {
            SetStatus("ProfileNameInvalid");
            return;
        }

        var endpoints = snapshot!.Devices.Where(device => device.State == AudioDeviceState.Active)
            .Select(device => new ProfileEndpoint(device.Id, device.Direction, device.VolumePercent, device.IsMuted,
                IncludeRoles ? device.DefaultRoles : AudioDeviceRoles.None))
            .Where(endpoint => endpoint.VolumePercent.HasValue || endpoint.IsMuted.HasValue || endpoint.Roles != AudioDeviceRoles.None)
            .ToArray();
        var profile = new AudioProfile(existing?.Id ?? Guid.NewGuid(), name, endpoints, existing?.Shortcut)
        {
            Microphone = existing?.Microphone
        };
        if (snapshot.Issues.HasFlag(AudioReadIssues.Unavailable) || !AudioProfileService.IsCompatible(profile))
        {
            SetStatus("ProfileNoDevices");
            return;
        }
        if (Persist(profile))
            SetStatus("ProfileSaved", profile.Name);
    }

    private void AssignShortcut()
    {
        var profile = Selected!;
        var text = Shortcut.Trim();
        var hadPrevious = registered.TryGetValue(profile.Id, out var previous);
        if (text.Length == 0)
        {
            if (Persist(profile with { Shortcut = null }))
            {
                Unregister(profile.Id);
                SetStatus("ProfileShortcutSaved");
            }
            return;
        }
        if (!ProfileShortcut.TryParse(text, out var gesture))
        {
            SetStatus("ProfileShortcutInvalid");
            return;
        }

        var same = hadPrevious && previous == gesture;
        if (!same && !shortcuts!.Register(profile.Id, gesture))
        {
            SetStatus("ProfileShortcutConflict");
            return;
        }
        if (!Persist(profile with { Shortcut = text }))
        {
            if (!same)
                shortcuts!.Unregister(profile.Id, gesture);
            return;
        }
        if (!same)
        {
            Unregister(profile.Id);
            registered[profile.Id] = gesture;
        }
        SetStatus("ProfileShortcutSaved");
    }

    private void Delete()
    {
        var profile = Selected!;
        if (!save(Profiles.Where(item => item.Id != profile.Id).ToArray()))
        {
            SetStatus("SaveError");
            return;
        }
        Unregister(profile.Id);
        Profiles.Remove(profile);
        Selected = null;
        SetStatus("ProfileRemoved", profile.Name);
    }

    private void Unregister(Guid profile)
    {
        if (registered.Remove(profile, out var gesture))
            shortcuts!.Unregister(profile, gesture);
    }

    private bool Persist(AudioProfile profile)
    {
        var current = Profiles.FirstOrDefault(item => item.Id == profile.Id);
        AudioProfile[] next = current is null ? [.. Profiles, profile] :
            Profiles.Select(item => item.Id == profile.Id ? profile : item).ToArray();
        if (!save(next))
        {
            SetStatus("SaveError");
            return false;
        }
        if (current is null)
            Profiles.Add(profile);
        else
            Profiles[Profiles.IndexOf(current)] = profile;
        Selected = profile;
        return true;
    }

    private void SetStatus(string key, params object[] values)
    {
        status = key;
        statusValues = values;
        Refresh();
    }

    private void Refresh()
    {
        UpdateLanguage();
        foreach (var command in commands)
            command.UpdateAvailability();
    }

    public void UpdateLanguage() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
}
