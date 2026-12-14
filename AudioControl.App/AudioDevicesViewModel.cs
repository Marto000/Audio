using System.ComponentModel;
using System.Windows.Input;
using System.Windows.Threading;
using AudioControl.Core;

namespace AudioControl.App;

internal sealed class AudioDevicesViewModel : INotifyPropertyChanged
{
    private readonly IAudioDeviceMonitor monitor;
    private readonly IAudioEndpointControl control;
    private readonly Dictionary<string, AudioEndpointRowViewModel> rows = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> levels = new(StringComparer.Ordinal);
    private readonly List<Task> retiring = [];
    private bool interrupted;
    private readonly Func<string, string> translate;
    private readonly Action<string, Exception> report;
    private readonly Dispatcher dispatcher;
    private readonly CancellationTokenSource lifetime = new();
    private Task? watch;
    private AudioDeviceSnapshot? snapshot;
    private bool refreshing = true;
    private readonly Func<VolumePolicy> volumePolicy;

    public AudioDevicesViewModel(IAudioDeviceMonitor monitor, IAudioEndpointControl control, Func<string, string> translate,
        Action<string, Exception> report, Dispatcher dispatcher, DefaultAudioDevicesViewModel? defaults = null,
        PersonalizationViewModel? personalization = null, Func<VolumePolicy>? volumePolicy = null)
    {
        this.monitor = monitor;
        this.volumePolicy = volumePolicy ?? VolumePolicy.Unrestricted;
        Personalization = personalization ?? new([], _ => true, translate);
        Personalization.FilterChanged += RefreshSections;
        Personalization.AppearanceChanged += RefreshPresentation;
        if (defaults is not null)
            defaults.Personalization = Personalization;
        NextFavorite = new UiCommand(SwitchFavorite);
        this.control = control;
        this.translate = translate;
        this.report = report;
        this.dispatcher = dispatcher;
        Defaults = defaults;
        Refresh = new UiCommand(RequestRefresh);
        Sections = [new(), new()];
        UpdateLanguage();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    internal AudioDeviceSnapshot? Snapshot => snapshot;
    public event Action<AudioDeviceSnapshot>? SnapshotChanged;
    internal bool HasPendingOperation => Defaults?.Busy == true || rows.Values.Any(row => row.HasPendingEdit) ||
        retiring.Any(task => !task.IsCompleted);

    public PersonalizationViewModel Personalization { get; }
    private bool developer;
    public void SetDeveloper(bool value)
    {
        developer = value;
        RefreshSections();
    }
    public StableRows<AudioEndpointRowViewModel> Favorites { get; } = [];
    public string FavoritesEmpty => Favorites.Count == 0 ? translate("FavoritesEmpty") : "";
    public ICommand NextFavorite { get; }
    public string NextFavoriteLabel => translate("NextFavorite");
    public bool CanSwitchFavorite => FavoriteOutputs().Any(device => device.Id != Featured?.Details.Id);
    public ICommand Refresh { get; }
    public string RefreshLabel => translate("AudioRefresh");
    public string FeaturedHeading => translate("AudioFeatured");
    public AudioEndpointRowViewModel? Featured { get; private set; }
    public AudioEndpointRowViewModel? FeaturedInput { get; private set; }
    public string FeaturedEmpty => Featured is null && snapshot is not null &&
        !snapshot.Issues.HasFlag(AudioReadIssues.Unavailable) ? translate("AudioNoFeatured") : "";
    public string InterruptedError => interrupted ? translate("AudioWriteUnavailable") : "";
    public string Status
    {
        get
        {
            if (refreshing)
                return translate("AudioLoading");

            var issues = snapshot?.Issues ?? AudioReadIssues.Unavailable;
            if (issues.HasFlag(AudioReadIssues.Unavailable))
                return translate("AudioUnavailable");
            if (issues.HasFlag(AudioReadIssues.PartialData))
                return translate("AudioPartial");
            if (issues.HasFlag(AudioReadIssues.Polling))
                return translate("AudioPolling");

            return "";
        }
    }

    public IReadOnlyList<AudioDeviceSection> Sections { get; }
    public DefaultAudioDevicesViewModel? Defaults { get; }

    public void RefreshVolumePolicy()
    {
        foreach (var row in rows.Values)
            row.RefreshVolumePolicy();
    }

    public void Start()
    {
        watch = WatchAsync(lifetime.Token);
        Defaults?.Probe();
    }

    public async Task StopAsync()
    {
        try
        {
            if (Defaults is not null)
                await Defaults.StopAsync();

            await Task.WhenAll(rows.Values.Select(row => row.FlushAsync()).ToArray());
        }
        finally
        {
            lifetime.Cancel();
            try
            {
                if (watch is not null)
                    await watch;

                await Task.WhenAll(retiring.Concat(rows.Values.Select(row => row.DetachAsync())));
            }
            finally { lifetime.Dispose(); }
        }
    }

    private void RequestRefresh()
    {
        refreshing = true;
        interrupted = false;
        Changed();
        if (watch is null || watch.IsCompleted)
            Start();
        else
        {
            monitor.Refresh();
            Defaults?.Probe();
        }
    }

    private async Task WatchAsync(CancellationToken token)
    {
        try
        {
            await foreach (var update in monitor.WatchAsync(token).ConfigureAwait(false))
            {
                await dispatcher.InvokeAsync(() =>
                {
                    var previous = snapshot;
                    snapshot = update;
                    SnapshotChanged?.Invoke(update);
                    var levelsOnly = !refreshing && previous is not null && previous.Issues == update.Issues &&
                        previous.Devices.Count == update.Devices.Count;
                    refreshing = false;
                    if (levelsOnly)
                    {
                        for (var i = 0; i < update.Devices.Count; i++)
                        {
                            var old = previous!.Devices[i];
                            var next = update.Devices[i];
                            if (old == next && (next.State != AudioDeviceState.Active || rows[next.Id].Matches(next)))
                                continue;
                            if (next.State != AudioDeviceState.Active ||
                                old with { VolumePercent = next.VolumePercent, IsMuted = next.IsMuted } != next)
                            {
                                levelsOnly = false;
                                break;
                            }
                            rows[next.Id].Update(next, CreateRow(next));
                        }
                    }
                    if (!levelsOnly)
                        UpdateLanguage();
                }, DispatcherPriority.Background, token).Task.ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error)
        {
            report("audio.watch", error);
            try
            {
                await dispatcher.InvokeAsync(MarkUnavailable, DispatcherPriority.Background, token).Task.ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        }
    }

    private void MarkUnavailable()
    {
        snapshot = new([], AudioReadIssues.Unavailable);
        SnapshotChanged?.Invoke(snapshot);
        refreshing = false;
        UpdateLanguage();
    }

    public void UpdateLanguage()
    {
        Defaults?.Update(snapshot);
        var active = (snapshot?.Devices ?? []).Where(device => device.State == AudioDeviceState.Active).ToArray();
        var activeIds = active.Select(device => device.Id).ToHashSet(StringComparer.Ordinal);
        retiring.RemoveAll(task => task.IsCompletedSuccessfully);
        foreach (var id in rows.Keys.Where(id => !activeIds.Contains(id)).ToArray())
        {
            var row = rows[id];
            interrupted |= row.HasPendingEdit;
            retiring.Add(row.DetachAsync());
            rows.Remove(id);
        }

        foreach (var device in active)
        {
            var details = CreateRow(device);
            if (rows.TryGetValue(device.Id, out var row))
                row.Update(device, details);
            else
                rows.Add(device.Id, new AudioEndpointRowViewModel(device, details, control, translate, report, dispatcher, Defaults, volumePolicy: volumePolicy));
        }

        var multimedia = active.FirstOrDefault(device => device.Direction == AudioDirection.Output &&
            device.DefaultRoles.HasFlag(AudioDeviceRoles.Multimedia));
        var input = active.FirstOrDefault(device => device.Direction == AudioDirection.Input &&
            device.DefaultRoles.HasFlag(AudioDeviceRoles.Multimedia));
        FeaturedInput = input is null ? null : rows[input.Id];
        Featured = multimedia is null ? null : rows[multimedia.Id];
        RefreshSections();
    }

    private void RefreshPresentation()
    {
        Defaults?.UpdateLanguage();
        foreach (var row in rows.Values)
            row.RefreshPresentation();
        RefreshSections();
    }

    public void SetPeaks(IReadOnlyDictionary<AudioSessionKey, int> peaks)
    {
        levels.Clear();
        foreach (var (key, level) in peaks)
            levels[key.EndpointId] = Math.Max(level, levels.GetValueOrDefault(key.EndpointId));
        foreach (var (id, row) in rows)
            row.Meter.SetPeak(levels.TryGetValue(id, out var level) ? level : null);
    }

    private IEnumerable<AudioDevice> FavoriteOutputs() =>
        (snapshot?.Devices ?? []).Where(device => device.Direction == AudioDirection.Output &&
            device.State == AudioDeviceState.Active && Personalization.Device(device.Id) is { Favorite: true, Hidden: false })
            .OrderBy(device => Personalization.Device(device.Id).Rank)
            .ThenBy(device => device.Name ?? device.Id, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(device => device.Id, StringComparer.Ordinal);

    private void SwitchFavorite()
    {
        var outputs = FavoriteOutputs().ToArray();
        if (outputs.Length == 0)
            return;

        var index = Array.FindIndex(outputs, device => device.Id == Featured?.Details.Id);
        var next = outputs[(index + 1) % outputs.Length];
        if (next.Id != Featured?.Details.Id)
            Defaults?.RequestChange(next.Id, AudioDirection.Output, DefaultAudioDevicesViewModel.MainRoles);
    }

    private void RefreshSections()
    {
        Favorites.Update((snapshot?.Devices ?? []).Where(d => d.State == AudioDeviceState.Active &&
            Personalization.Device(d.Id) is { Favorite: true, Hidden: false }).Select(d => rows[d.Id])
            .OrderBy(row => row.Editor?.Rank).ThenBy(row => row.Name).ToArray());
        UpdateSection(Sections[0], AudioDirection.Output, "AudioOutputs", "AudioNoOutputs");
        UpdateSection(Sections[1], AudioDirection.Input, "AudioInputs", "AudioNoInputs");
        Changed();
    }

    private void UpdateSection(AudioDeviceSection section, AudioDirection direction, string heading, string empty)
    {
        var devices = (snapshot?.Devices ?? [])
            .Where(device => device.Direction == direction)
            .Where(device => Personalization.ShowHidden || !Personalization.Device(device.Id).Hidden)
            .Where(device => Personalization.Matches(device.Name ?? translate("AudioUnnamed")) ||
                Personalization.Matches(Personalization.Device(device.Id).Alias))
            .OrderBy(device => Personalization.Device(device.Id).Rank)
            .ThenByDescending(device => device.DefaultRoles != AudioDeviceRoles.None)
            .ThenBy(device => device.Name ?? device.Id, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();

        var active = devices.Where(device => device.State == AudioDeviceState.Active).Select(device => rows[device.Id]).ToArray();
        var inactive = devices.Where(device => device.State != AudioDeviceState.Active &&
            (direction != AudioDirection.Input || developer || device.State == AudioDeviceState.Disabled))
            .Select(CreateRow).ToArray();
        var readFailures = AudioReadIssues.Unavailable | AudioReadIssues.PartialData;
        var showEmpty = snapshot is not null && (snapshot.Issues & readFailures) == 0 && active.Length == 0;
        section.Update(translate(heading), showEmpty ? translate(empty) : "",
            string.Format(translate("AudioInactive"), inactive.Length), active, inactive);
    }

    private AudioDeviceRow CreateRow(AudioDevice device)
    {
        List<string> roles = [];
        if (device.DefaultRoles.HasFlag(AudioDeviceRoles.Console))
            roles.Add(translate("RoleConsole"));
        if (device.DefaultRoles.HasFlag(AudioDeviceRoles.Multimedia))
            roles.Add(translate("RoleMultimedia"));
        if (device.DefaultRoles.HasFlag(AudioDeviceRoles.Communications))
            roles.Add(translate("RoleCommunications"));

        var volume = device.VolumePercent is int percent ? $"{percent} %" : translate("AudioNotAvailable");
        var mute = device.IsMuted switch
        {
            true => translate("AudioMuted"),
            false => translate("AudioUnmuted"),
            null => translate("AudioNotAvailable")
        };

        return new(device.Id, device.Name ?? translate("AudioUnnamed"), translate($"AudioState{device.State}"),
            roles.Count == 0 ? "" : string.Format(translate("AudioDefault"), string.Join(", ", roles)),
            string.Format(translate("AudioVolume"), volume),
            string.Format(translate("AudioMute"), mute)) { Editor = Personalization.Device(device.Id) };
    }

    private void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
}

internal sealed class AudioDeviceSection : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Heading { get; private set; } = "";
    public string Empty { get; private set; } = "";
    public string InactiveLabel { get; private set; } = "";
    public bool HasInactive => Inactive.Count > 0;
    public StableRows<AudioEndpointRowViewModel> Active { get; } = [];
    public IReadOnlyList<AudioDeviceRow> Inactive { get; private set; } = [];

    public void Update(string heading, string empty, string inactiveLabel,
        IReadOnlyList<AudioEndpointRowViewModel> active, IReadOnlyList<AudioDeviceRow> inactive)
    {
        Heading = heading;
        Empty = empty;
        InactiveLabel = inactiveLabel;
        Active.Update(active);
        if (!Inactive.SequenceEqual(inactive))
            Inactive = inactive;

        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }
}
internal sealed record AudioDeviceRow(string Id, string Name, string State, string DefaultRoles, string Volume, string Mute)
{
    public ItemEditor? Editor { get; init; }
}
