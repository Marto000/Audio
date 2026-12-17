using System.ComponentModel;
using System.Windows.Input;
using AudioControl.Core;

namespace AudioControl.App;

internal sealed class DefaultAudioDevicesViewModel : INotifyPropertyChanged
{
    internal const AudioDeviceRoles MainRoles = AudioDeviceRoles.Console | AudioDeviceRoles.Multimedia;

    private readonly IDefaultAudioDeviceControl control;
    private readonly Action refresh;
    private readonly Action openSettings;
    private readonly Func<string, string> translate;
    private readonly Action<string, Exception> report;
    private DefaultDeviceSupport? support;
    private AudioReadIssues issues = AudioReadIssues.Unavailable;
    private AudioDevice[] active = [];
    private Task operation = Task.CompletedTask;
    private bool busy;
    private bool closing;
    private bool settingsFailed;
    private DefaultDeviceChangeResult? result;

    public DefaultAudioDevicesViewModel(IDefaultAudioDeviceControl control, Action refresh, Action openSettings,
        Func<string, string> translate, Action<string, Exception> report)
    {
        this.control = control;
        this.refresh = refresh;
        this.openSettings = openSettings;
        this.translate = translate;
        this.report = report;
        OpenSettings = new UiCommand(() => _ = OpenSettingsAsync());
        MainSelectors =
        [
            new(AudioDirection.Output, MainRoles, "DefaultMainOutput"),
            new(AudioDirection.Input, MainRoles, "DefaultMainInput"),
            new(AudioDirection.Output, AudioDeviceRoles.Communications, "DefaultCommOutput"),
            new(AudioDirection.Input, AudioDeviceRoles.Communications, "DefaultCommInput")
        ];
        AdvancedSelectors =
        [
            new(AudioDirection.Output, AudioDeviceRoles.Console, "DefaultConsoleOutput"),
            new(AudioDirection.Output, AudioDeviceRoles.Multimedia, "DefaultMediaOutput"),
            new(AudioDirection.Input, AudioDeviceRoles.Console, "DefaultConsoleInput"),
            new(AudioDirection.Input, AudioDeviceRoles.Multimedia, "DefaultMediaInput"),
            new(AudioDirection.Output, AudioDeviceRoles.Communications, "DefaultCommOutput"),
            new(AudioDirection.Input, AudioDeviceRoles.Communications, "DefaultCommInput")
        ];
        UpdateLanguage();
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public PersonalizationViewModel? Personalization { get; set; }
    public ICommand OpenSettings { get; }
    public IReadOnlyList<DefaultDeviceSelector> MainSelectors { get; }
    public IEnumerable<DefaultDeviceSelector> PrimarySelectors => MainSelectors.Take(2);
    public IReadOnlyList<DefaultDeviceSelector> AdvancedSelectors { get; }
    public string SettingsLabel => translate("DefaultOpenSettings");
    public string AdvancedLabel => translate("DefaultAdvanced");
    public string QuickOutputLabel => translate("DefaultQuickOutput");
    internal bool Busy => busy;
    private bool virtualBusy;
    public bool CanChange => !closing && !busy && !virtualBusy && support == DefaultDeviceSupport.Available;

    internal void SetVirtualBusy(bool value)
    {
        if (value == virtualBusy)
            return;
        virtualBusy = value;
        Changed();
    }
    public string Status => busy ? translate("DefaultWorking") : support switch
    {
        null => translate("DefaultChecking"),
        DefaultDeviceSupport.Unsupported => translate("DefaultUnsupported"),
        DefaultDeviceSupport.AccessDenied => translate("DefaultAccessDenied"),
        DefaultDeviceSupport.Failed => translate("DefaultFailed"),
        _ => ""
    };
    public string SettingsError => settingsFailed ? translate("DefaultSettingsError") : "";

    public string Result
    {
        get
        {
            if (result is null)
                return "";

            var all = result.Roles.Count > 0 && result.Roles.All(role => role.Succeeded);
            var some = result.Roles.Any(role => role.Succeeded);
            return string.Join(Environment.NewLine, new[] { translate(all ? "DefaultConfirmed" : some ? "DefaultPartial" : "DefaultNotConfirmed") }
                .Concat(result.Roles.Select(DescribeResult)));
        }
    }

    public void Probe()
    {
        if (!busy && !closing)
            operation = ProbeAsync();
    }

    public Task StopAsync()
    {
        closing = true;
        Changed();
        return operation;
    }

    public void Update(AudioDeviceSnapshot? snapshot)
    {
        var devices = (snapshot?.Devices ?? []).Where(device => device.State == AudioDeviceState.Active)
            .Select(device => device with { VolumePercent = null, IsMuted = null }).ToArray();
        var readIssues = snapshot?.Issues ?? AudioReadIssues.Unavailable;
        if (readIssues == issues && active.SequenceEqual(devices))
            return;

        active = devices;
        issues = readIssues;
        UpdateLanguage();
    }

    public void UpdateLanguage()
    {
        foreach (var selector in MainSelectors.Concat(AdvancedSelectors))
            UpdateSelector(selector);

        Changed();
    }

    public void RequestChange(string id, AudioDirection direction, AudioDeviceRoles roles)
    {
        if (CanChange && active.Any(device => device.Direction == direction && device.Id == id))
            operation = ChangeAsync(id, direction, roles);
    }

    private async Task ProbeAsync()
    {
        busy = true;
        Changed();
        try { support = await control.ProbeAsync(CancellationToken.None); }
        catch (Exception error)
        {
            report("ui.audio.default.probe", error);
            support = DefaultDeviceSupport.Failed;
        }
        finally
        {
            busy = false;
            Changed();
        }
    }

    private async Task ChangeAsync(string id, AudioDirection direction, AudioDeviceRoles roles)
    {
        busy = true;
        result = null;
        Changed();
        try
        {
            result = await control.SetDefaultAsync(id, direction, roles, CancellationToken.None);
            support = result.Support;
        }
        catch (Exception error)
        {
            report("ui.audio.default.change", error);
            support = DefaultDeviceSupport.Failed;
        }
        finally
        {
            refresh();
            busy = false;
            Changed();
        }
    }

    private async Task OpenSettingsAsync()
    {
        settingsFailed = false;
        try { await Task.Run(openSettings); }
        catch (Exception error)
        {
            report("ui.audio.default.settings", error);
            settingsFailed = true;
        }

        Changed();
    }

    private void UpdateSelector(DefaultDeviceSelector selector)
    {
        var devices = active.Where(device => device.Direction == selector.Direction)
            .OrderBy(device => device.Name ?? device.Id, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
        var effective = selector.Roles == MainRoles
            ? MainSelection(devices)
            : EffectiveName(devices, selector.Roles);
        var choices = devices.Where(device => Personalization?.Device(device.Id).Hidden != true)
            .OrderBy(device => Personalization?.Device(device.Id).Rank).Select(device => new DefaultDeviceChoice(Name(device), device.DefaultRoles.HasFlag(selector.Roles),
            new UiCommand(() =>
            {
                selector.IsExpanded = false;
                RequestChange(device.Id, selector.Direction, selector.Roles);
            }))).ToArray();
        selector.Update(translate(selector.LabelKey), effective, choices);
    }

    private string MainSelection(AudioDevice[] devices)
    {
        var console = devices.FirstOrDefault(device => device.DefaultRoles.HasFlag(AudioDeviceRoles.Console));
        var multimedia = devices.FirstOrDefault(device => device.DefaultRoles.HasFlag(AudioDeviceRoles.Multimedia));
        return console?.Id == multimedia?.Id
            ? EffectiveName(devices, AudioDeviceRoles.Multimedia)
            : string.Format(translate("DefaultSplit"), EffectiveName(devices, AudioDeviceRoles.Console),
                EffectiveName(devices, AudioDeviceRoles.Multimedia));
    }

    private string EffectiveName(AudioDevice[] devices, AudioDeviceRoles role)
    {
        var device = devices.FirstOrDefault(device => device.DefaultRoles.HasFlag(role));
        if (device is not null)
            return Name(device);

        return MissingName(issues.HasFlag(AudioReadIssues.Unavailable) || issues.HasFlag(AudioReadIssues.PartialData));
    }

    private string DescribeResult(DefaultRoleResult role)
    {
        var summary = string.Format(translate("DefaultRoleResult"), translate($"Role{role.Role}"),
            translate($"DefaultRole{role.Status}"));
        if (!role.Verified)
            return summary;

        var device = active.FirstOrDefault(device => device.Id == role.EffectiveId);
        var effective = device is not null ? Name(device) : MissingName(role.EffectiveId is not null);
        return string.Format(translate("DefaultResultEffective"), summary, effective);
    }

    private string Name(AudioDevice device)
    {
        var original = device.Name ?? translate("AudioUnnamed");
        return Personalization?.Device(device.Id).Display(original) ?? original;
    }
    private string MissingName(bool unknown) => translate(unknown ? "DefaultUnknown" : "DefaultNone");
    private void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
}

internal sealed class DefaultDeviceSelector(AudioDirection direction, AudioDeviceRoles roles, string labelKey) : INotifyPropertyChanged
{
    private bool expanded;

    public event PropertyChangedEventHandler? PropertyChanged;
    public AudioDirection Direction { get; } = direction;
    public AudioDeviceRoles Roles { get; } = roles;
    public string LabelKey { get; } = labelKey;
    public string Header { get; private set; } = "";
    public IReadOnlyList<DefaultDeviceChoice> Choices { get; private set; } = [];
    public bool HasChoices => Choices.Count != 0;
    public string Symbol => (Direction, Roles) switch
    {
        (AudioDirection.Input, AudioDeviceRoles.Communications) => "\uE717",
        (AudioDirection.Output, AudioDeviceRoles.Communications) => "\uE7F6",
        (AudioDirection.Input, _) => "\uE720",
        _ => "\uE767"
    };
    public bool IsPrimaryOutput => Direction == AudioDirection.Output && Roles == DefaultAudioDevicesViewModel.MainRoles;
    public bool IsExpanded
    {
        get => expanded;
        set
        {
            if (expanded == value)
                return;

            expanded = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsExpanded)));
        }
    }

    public void Update(string label, string effective, IReadOnlyList<DefaultDeviceChoice> choices)
    {
        Header = $"{label} · {effective}";
        Choices = choices;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }
}

internal sealed record DefaultDeviceChoice(string Name, bool IsCurrent, ICommand Choose)
{
    public bool CanChoose => !IsCurrent;
}
