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
    private readonly List<Task> retiring = [];
    private bool interrupted;
    private readonly Func<string, string> translate;
    private readonly Action<string, Exception> report;
    private readonly Dispatcher dispatcher;
    private readonly CancellationTokenSource lifetime = new();
    private Task? watch;
    private AudioDeviceSnapshot? snapshot;
    private bool refreshing = true;

    public AudioDevicesViewModel(IAudioDeviceMonitor monitor, IAudioEndpointControl control, Func<string, string> translate,
        Action<string, Exception> report, Dispatcher dispatcher, DefaultAudioDevicesViewModel? defaults = null)
    {
        this.monitor = monitor;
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

    public event Action<AudioDeviceSnapshot>? SnapshotChanged;

    public ICommand Refresh { get; }
    public string RefreshLabel => translate("AudioRefresh");
    public string FeaturedHeading => translate("AudioFeatured");
    public AudioEndpointRowViewModel? Featured { get; private set; }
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
                    snapshot = update;
                    SnapshotChanged?.Invoke(update);
                    refreshing = false;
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
                rows.Add(device.Id, new AudioEndpointRowViewModel(device, details, control, translate, report, dispatcher, Defaults));
        }

        var multimedia = active.FirstOrDefault(device => device.Direction == AudioDirection.Output &&
            device.DefaultRoles.HasFlag(AudioDeviceRoles.Multimedia));
        Featured = multimedia is null ? null : rows[multimedia.Id];
        UpdateSection(Sections[0], AudioDirection.Output, "AudioOutputs", "AudioNoOutputs");
        UpdateSection(Sections[1], AudioDirection.Input, "AudioInputs", "AudioNoInputs");
        Changed();
    }

    private void UpdateSection(AudioDeviceSection section, AudioDirection direction, string heading, string empty)
    {
        var devices = (snapshot?.Devices ?? [])
            .Where(device => device.Direction == direction)
            .OrderByDescending(device => device.DefaultRoles != AudioDeviceRoles.None)
            .ThenBy(device => device.Name ?? device.Id, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();

        var active = devices.Where(device => device.State == AudioDeviceState.Active).Select(device => rows[device.Id]).ToArray();
        var inactive = devices.Where(device => device.State != AudioDeviceState.Active).Select(CreateRow).ToArray();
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
            string.Format(translate("AudioMute"), mute));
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
    public IReadOnlyList<AudioEndpointRowViewModel> Active { get; private set; } = [];
    public IReadOnlyList<AudioDeviceRow> Inactive { get; private set; } = [];

    public void Update(string heading, string empty, string inactiveLabel,
        IReadOnlyList<AudioEndpointRowViewModel> active, IReadOnlyList<AudioDeviceRow> inactive)
    {
        Heading = heading;
        Empty = empty;
        InactiveLabel = inactiveLabel;
        if (!Active.SequenceEqual(active))
            Active = active;
        if (!Inactive.SequenceEqual(inactive))
            Inactive = inactive;

        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }
}
internal sealed record AudioDeviceRow(string Id, string Name, string State, string DefaultRoles, string Volume, string Mute);
