using System.ComponentModel;
using System.IO;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AudioControl.Core;

namespace AudioControl.App;

internal sealed class MixerViewModel : INotifyPropertyChanged
{
    private static readonly IReadOnlyDictionary<AudioSessionKey, int> NoPeaks = new Dictionary<AudioSessionKey, int>();
    private readonly IAudioSessionMonitor monitor;
    private readonly IAudioSessionControl? control;
    private readonly IApplicationRouting? routing;
    internal RoutingActivity RoutingActivity { get; } = new();
    private readonly CancellationTokenSource routingLifetime = new();
    private AudioDevice[] routingOutputs = [];
    private bool routingTopologyComplete;
    private readonly DispatcherTimer volumeTimer;
    private readonly Dictionary<AudioSessionKey, MixerSessionRow> sessionRows = new();
    private readonly List<Task> writes = [];
    private VolumeDraft? draft;
    private Task levelWrite = Task.CompletedTask;
    private bool waitingForWrite;
    private long requestNumber;
    private long lastNotice;
    private (int Succeeded, int Total) writeSummary;
    private bool stopping;
    private readonly Func<string, string> translate;
    private readonly Action<string, Exception> report;
    private readonly Dispatcher dispatcher;
    private readonly CancellationTokenSource lifetime = new();
    private readonly Dictionary<AudioSessionGroupKey, MixerGroupRow> rows = new();
    private AudioSessionInventory? inventory;
    private IReadOnlyDictionary<AudioSessionKey, int> peaks = NoPeaks;
    private AudioSessionEndpoint[] endpoints = [];
    private Task? watch;
    private bool visible;
    private bool showGroups = true;
    private bool showEndpoints = true;
    private bool refreshing = true;
    private readonly Func<VolumePolicy> volumePolicy;
    private bool windowsMixerFailed;
    private string search = "";
    private string endpointFilter = "";
    private AudioSessionFilter stateFilter;

    public MixerViewModel(IAudioSessionMonitor monitor, Func<string, string> translate,
        Action<string, Exception> report, Dispatcher dispatcher, IApplicationRouting? routing = null,
        PersonalizationViewModel? personalization = null, Func<VolumePolicy>? volumePolicy = null)
    {
        this.monitor = monitor;
        this.volumePolicy = volumePolicy ?? VolumePolicy.Unrestricted;
        Personalization = personalization ?? new([], _ => true, translate);
        Personalization.FilterChanged += UpdateGroups;
        Personalization.AppearanceChanged += UpdateEndpointOptions;
        this.routing = routing;
        RoutingActivity.Changed += () =>
        {
            foreach (var row in rows.Values)
                row.Routing?.Notify();
        };
        OpenWindowsMixer = new UiCommand(() =>
        {
            try
            {
                WindowsSoundSettings.OpenVolumeMixer();
                windowsMixerFailed = false;
            }
            catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                report("ui.audio.routing.settings", error);
                windowsMixerFailed = true;
            }
            Changed(nameof(WindowsMixerError));
        });
        control = monitor as IAudioSessionControl;
        volumeTimer = new DispatcherTimer(DispatcherPriority.Input, dispatcher)
        {
            Interval = AudioEndpointRowViewModel.VolumeDelay
        };
        volumeTimer.Tick += (_, _) =>
        {
            volumeTimer.Stop();
            if (levelWrite.IsCompleted)
                CommitDraft();
            else
                waitingForWrite = true;
        };
        this.translate = translate;
        this.report = report;
        this.dispatcher = dispatcher;
        Refresh = new UiCommand(() =>
        {
            refreshing = true;
            Changed(nameof(Empty));
            Changed(nameof(Status));
            if (watch is null || watch.IsCompleted)
                Start();
            else
                monitor.Refresh();
        });
        UpdateLanguage();
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public PersonalizationViewModel Personalization { get; }
    internal AudioSessionInventory? Inventory => inventory;
    internal IReadOnlyDictionary<AudioSessionKey, int> Peaks => peaks;
    public event Action<IReadOnlyDictionary<AudioSessionKey, int>>? PeaksChanged;
    public ICommand Refresh { get; }
    public ICommand OpenWindowsMixer { get; }
    internal bool RoutingEnabled => routing?.TrialEnabled == true;
    public string WindowsMixerLabel => translate("RoutingOpenSettings");
    public string WindowsMixerError => windowsMixerFailed ? translate("RoutingSettingsFailed") : "";
    public string SearchLabel => translate("MixerSearch");
    public string EndpointLabel => translate("MixerEndpoint");
    public string StateLabel => translate("MixerState");
    public string RefreshLabel => translate("AudioRefresh");
    public string Status => refreshing ? translate("MixerLoading") : inventory?.HasErrors == true ? translate("MixerPartial") : "";
    public string WriteNotice => WriteSummary(translate, writeSummary.Succeeded, writeSummary.Total);
    public string Empty => !refreshing && inventory is { HasErrors: false } && Groups.Count == 0
        ? translate(inventory.Sessions.Count == 0 ? "MixerNoSessions" : "MixerEmpty") : "";
    public IReadOnlyList<MixerEndpointOption> EndpointOptions { get; private set; } = [];
    public IReadOnlyList<MixerStateOption> StateOptions { get; private set; } = [];
    public StableRows<MixerGroupRow> Groups { get; } = [];

    public string Search
    {
        get => search;
        set
        {
            if (search == value)
                return;
            CommitDraft();
            search = value;
            UpdateGroups();
        }
    }

    public string EndpointFilter
    {
        get => endpointFilter;
        set
        {
            if (endpointFilter == (value ?? ""))
                return;
            CommitDraft();
            endpointFilter = value ?? "";
            UpdateGroups();
        }
    }

    public AudioSessionFilter StateFilter
    {
        get => stateFilter;
        set
        {
            if (stateFilter == value)
                return;
            CommitDraft();
            stateFilter = value;
            UpdateGroups();
        }
    }

    public void Start() => watch = WatchAsync(lifetime.Token);

    public async Task StopAsync()
    {
        monitor.SetMeteringEnabled(false);
        CommitDraft();
        stopping = true;
        routingLifetime.Cancel();
        try { await Task.WhenAll(writes); }
        finally
        {
            lifetime.Cancel();
            try
            {
                if (watch is not null)
                    await watch;
            }
            finally
            {
                lifetime.Dispose();
                routingLifetime.Dispose();
            }
        }
    }

    public void SetVisible(bool value, bool groups = true, bool devices = true)
    {
        if (visible != value)
        {
            visible = value;
            monitor.SetMeteringEnabled(value);
            if (!value)
                peaks = NoPeaks;
        }
        // Keep the latest sample for diagnostics and repaint only the displayed rows.
        if (showGroups != (value && groups))
        {
            showGroups = value && groups;
            foreach (var group in Groups)
                group.UpdatePeaks(showGroups ? peaks : NoPeaks);
        }
        if (showEndpoints != (value && devices))
        {
            showEndpoints = value && devices;
            PeaksChanged?.Invoke(showEndpoints ? peaks : NoPeaks);
        }
    }

    public void SetEndpoints(AudioDeviceSnapshot snapshot)
    {
        var outputs = snapshot.Devices
            .Where(device => device.Direction == AudioDirection.Output)
            .Select(device => device with { VolumePercent = null, IsMuted = null })
            .OrderBy(device => device.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(device => device.Id, StringComparer.Ordinal).ToArray();
        var next = outputs.Where(device => device.State == AudioDeviceState.Active)
            .Select(device => new AudioSessionEndpoint(device.Id, device.Name ?? "")).ToArray();
        var complete = (snapshot.Issues & (AudioReadIssues.Unavailable | AudioReadIssues.PartialData)) == 0;
        var routesChanged = routing is not null && (!routingOutputs.SequenceEqual(outputs) || routingTopologyComplete != complete);
        if (routesChanged)
            routingOutputs = outputs;
        routingTopologyComplete = complete;
        if (endpoints.SequenceEqual(next))
        {
            if (routesChanged)
                UpdateGroups();
            return;
        }

        endpoints = next;
        monitor.SetEndpoints(next);
        UpdateEndpointOptions();
    }

    public void UpdateLanguage()
    {
        StateOptions = Enum.GetValues<AudioSessionFilter>().Select(state => new MixerStateOption(state,
            translate($"MixerFilter{state}"))).ToArray();
        UpdateEndpointOptions();
        Changed(null);
    }

    private void UpdateEndpointOptions()
    {
        var previousFilter = endpointFilter;
        EndpointOptions = [new("", translate("MixerAllEndpoints")), .. endpoints.Select(endpoint =>
            new MixerEndpointOption(endpoint.Id, Personalization.Device(endpoint.Id).Display(
                string.IsNullOrWhiteSpace(endpoint.Name) ? translate("AudioUnnamed") : endpoint.Name)))];
        // Setting ItemsSource can clear a ComboBox selection. Restore a still valid filter.
        endpointFilter = previousFilter;
        Changed(nameof(EndpointOptions));
        endpointFilter = endpoints.Any(endpoint => endpoint.Id == previousFilter) ? previousFilter : "";
        Changed(nameof(EndpointFilter));
        UpdateGroups();
    }

    private async Task WatchAsync(CancellationToken token)
    {
        try
        {
            await foreach (var update in monitor.WatchAsync(token).ConfigureAwait(false))
                await dispatcher.InvokeAsync(() => Apply(update), DispatcherPriority.Background, token).Task.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error)
        {
            report("ui.audio.sessions", error);
            try
            {
                await dispatcher.InvokeAsync(() =>
                {
                    Apply(new(new([], HasErrors: true) { Revision = inventory?.Revision ?? 0 }, NoPeaks));
                }, DispatcherPriority.Background, token).Task.ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        }
    }

    private void Apply(AudioMixerSnapshot update)
    {
        if (refreshing)
        {
            refreshing = false;
            Changed(nameof(Empty));
            Changed(nameof(Status));
        }

        if (inventory is { } current && update.Inventory.Revision < current.Revision)
            return;

        ApplyInventory(update.Inventory);
        ApplyPeaks(visible ? update.Peaks : NoPeaks);
    }

    public event Action<AudioSessionInventory>? InventoryChanged;

    private void ApplyInventory(AudioSessionInventory value)
    {
        if (ReferenceEquals(inventory, value) || inventory is { } current && value.Revision < current.Revision)
            return;

        inventory = value;
        InventoryChanged?.Invoke(value);
        UpdateGroups();
        Changed(nameof(Status));
    }

    internal event Action<IReadOnlyDictionary<AudioSessionKey, int>>? MeterSample;

    private void ApplyPeaks(IReadOnlyDictionary<AudioSessionKey, int> values)
    {
        peaks = values;
        MeterSample?.Invoke(values);
        if (showEndpoints)
            PeaksChanged?.Invoke(values);
        if (showGroups)
            foreach (var group in Groups)
                group.UpdatePeaks(values);
    }

    private void UpdateGroups()
    {
        var sessions = inventory?.Sessions ?? [];
        var sessionKeys = sessions.Select(session => session.Key).ToHashSet();
        foreach (var key in sessionRows.Keys.Where(key => !sessionKeys.Contains(key)).ToArray())
            sessionRows.Remove(key);

        var unfiltered = AudioSessionGrouping.Build(sessions);
        var allGroups = unfiltered.ToDictionary(group => group.Key);
        foreach (var key in rows.Keys.Where(key => !allGroups.ContainsKey(key)).ToArray())
        {
            rows[key].Routing?.Update([], routingOutputs);
            rows.Remove(key);
        }

        var filter = !Personalization.Browsing || string.IsNullOrEmpty(endpointFilter) ? null : endpointFilter;
        var state = Personalization.Browsing ? stateFilter : AudioSessionFilter.All;
        var query = Personalization.Browsing ? search.Trim() : Personalization.Search.Trim();
        var groups = new List<MixerGroupRow>();
        var matching = filter is null && state == AudioSessionFilter.All ? unfiltered :
            AudioSessionGrouping.Build(sessions.Where(session => AudioSessionGrouping.Matches(session, filter, state)));
        foreach (var group in matching)
        {
            var original = SessionName(group.Sessions[0]);
            var editor = Personalization.Application(group.Key);
            var name = editor is { Alias.Length: > 0 } ? editor.Alias : original;
            if (query.Length > 0 && !name.Contains(query, StringComparison.CurrentCultureIgnoreCase) &&
                !group.Sessions.Any(session => SessionName(session).Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                    session.ProcessId?.ToString() == query))
                continue;

            if (!rows.TryGetValue(group.Key, out var row))
                rows.Add(group.Key, row = new MixerGroupRow(this, translate)
                {
                    Editor = editor,
                    Routing = routing is null ? null : new MixerRoutingRow(routing, translate, () => routingLifetime.Token,
                        TrackRoutingTask, monitor.Refresh, RoutingActivity)
                });

            row.OriginalName = name == original ? "" : original;
            row.Update(group, name, group.Sessions.Select(UpdateSessionRow).ToArray(), EndpointName,
                filter is not null || state != AudioSessionFilter.All);
            row.UpdatePeaks(showGroups ? peaks : NoPeaks);
            groups.Add(row);
        }

        var routeLabels = routing is null ? routingOutputs : Personalization.WithAliases(new(routingOutputs)).Devices;
        foreach (var (key, row) in rows)
            row.Routing?.Update(allGroups[key].Sessions, routeLabels, routingTopologyComplete,
                inventory?.Revision ?? 0, inventory?.HasErrors != true);

        var ordered = groups.OrderBy(group => group.Editor?.Rank ?? int.MaxValue)
            .ThenBy(group => group.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        if (Groups.Update(ordered))
            Changed(nameof(Groups));
        Changed(nameof(Empty));
    }

    private void TrackRoutingTask(Task task)
    {
        writes.RemoveAll(work => work.IsCompletedSuccessfully);
        writes.Add(task);
    }

    private MixerSessionRow UpdateSessionRow(AudioSession session)
    {
        var pid = session.ProcessId is uint id ? string.Format(translate("MixerPid"), id) : translate("MixerUnknownProcess");
        if (session.IsMultiProcess)
            pid = string.Format(translate("MixerMultiProcess"), pid);

        if (!sessionRows.TryGetValue(session.Key, out var row))
            sessionRows.Add(session.Key, row = new MixerSessionRow(this, translate, session.Key));

        row.Update(session, EndpointName(session), pid, translate($"MixerSession{session.State}"),
            string.Format(translate("MixerIdentifiers"), session.SessionId ?? "—", session.InstanceId ?? "—"));
        return row;
    }

    internal VolumePolicy Policy => volumePolicy();

    public void RefreshVolumePolicy()
    {
        if (Policy.Locked)
            CommitDraft(); // Discards the pending request when locked.
        foreach (var row in rows.Values)
            row.RefreshVolumePolicy();
        foreach (var row in sessionRows.Values)
            row.RefreshVolumePolicy();
    }

    internal bool HasPendingOperation => draft is not null || RoutingActivity.Writing || writes.Any(task => !task.IsCompleted);
    internal bool CanWrite => control is not null && !stopping;

    internal void RequestVolume(MixerControlRow row, int value, bool immediate = false)
    {
        if (!row.CanVolume)
            return;

        if (draft is { } other && (other.Row != row || immediate))
            CommitDraft();

        var targets = draft?.Targets ?? row.DragTargets ?? row.Targets;

        draft = new(row, targets, Policy.Limit(value));
        row.SetDraft(draft.Percent);
        if (immediate)
            CommitDraft();
        else if (!volumeTimer.IsEnabled && !waitingForWrite)
            volumeTimer.Start();
    }

    internal void RequestMute(MixerControlRow row)
    {
        if (!row.CanWrite)
            return;

        CommitDraft();
        QueueWrite(row, row.Targets, null);
    }

    internal void CommitDraft()
    {
        volumeTimer.Stop();
        waitingForWrite = false;
        if (draft is not { } pending)
            return;

        draft = null;
        var policy = Policy;
        if (!policy.Locked)
            QueueWrite(pending.Row, pending.Targets, policy.Limit(pending.Percent));
        pending.Row.SetDraft(null);
    }

    private void QueueWrite(MixerControlRow row, IReadOnlyList<AudioSessionTarget> targets, int? percent)
    {
        writes.RemoveAll(task => task.IsCompletedSuccessfully);
        var task = WriteAsync(row, targets, percent);
        writes.Add(task);
        if (percent.HasValue)
        {
            levelWrite = task;
            if (!task.IsCompleted)
                _ = DrainAfterWriteAsync(task);
        }
    }

    private async Task DrainAfterWriteAsync(Task task)
    {
        await task;
        if (waitingForWrite && task == levelWrite)
            CommitDraft();
    }

    private async Task WriteAsync(MixerControlRow row, IReadOnlyList<AudioSessionTarget> targets, int? percent)
    {
        var number = ++requestNumber;
        row.BeginWrite(number, percent);
        try
        {
            var operation = await (percent is int volume
                ? control!.SetVolumeAsync(targets, volume)
                : control!.ToggleMuteAsync(targets));
            if (stopping)
                return;

            ApplyInventory(operation.Inventory);
            foreach (var result in operation.Results)
            {
                if (sessionRows.TryGetValue(result.Target.Key, out var individual) && individual.LastTarget == result.Target)
                    individual.ShowResult(number, result.Status);
            }

            var succeeded = operation.Results.Count(result => result.Succeeded);
            if (row is MixerGroupRow or GamingRow)
                row.ShowSummary(number, succeeded, operation.Results.Count);
            ShowWriteNotice(number, succeeded, operation.Results.Count);
        }
        catch (Exception error)
        {
            if (stopping)
                return;

            report("ui.audio.sessions.control", error);
            if (row is MixerGroupRow)
                row.ShowSummary(number, 0, targets.Count);
            else
                row.ShowResult(number, AudioSessionWriteStatus.Failed);
            ShowWriteNotice(number, 0, targets.Count);
        }
        finally { row.EndWrite(number); }
    }

    private void ShowWriteNotice(long number, int succeeded, int count)
    {
        if (number < lastNotice)
            return;

        lastNotice = number;
        writeSummary = (succeeded, count);
        Changed(nameof(WriteNotice));
    }

    internal static string WriteSummary(Func<string, string> translate, int succeeded, int total) =>
        succeeded == total ? "" : string.Format(translate("MixerWriteSummary"), succeeded, total);

    private sealed record VolumeDraft(MixerControlRow Row, IReadOnlyList<AudioSessionTarget> Targets, int Percent);

    internal string SessionName(AudioSession session)
    {
        if (session.IsSystemSound)
            return translate("MixerSystem");
        if (!string.IsNullOrWhiteSpace(session.Application?.Name))
            return session.Application.Name;
        if (!string.IsNullOrWhiteSpace(session.DisplayName))
            return session.DisplayName;

        return session.ProcessId is uint pid && pid != 0
            ? string.Format(translate("MixerFallbackProcess"), pid)
            : translate("MixerUnknownProcess");
    }

    private string EndpointName(AudioSession session) =>
        Personalization.Device(session.Key.EndpointId).Display(
            string.IsNullOrWhiteSpace(session.EndpointName) ? translate("AudioUnnamed") : session.EndpointName);

    private void Changed(string? property) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}

// WPF list-item automation can use the item's string representation as its accessible name.
internal sealed record MixerEndpointOption(string Id, string Name)
{
    public override string ToString() => Name;
}

internal sealed record MixerStateOption(AudioSessionFilter Value, string Name)
{
    public override string ToString() => Name;
}

internal class MixerMeterRow(Func<string, string> translate) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    private static readonly PropertyChangedEventArgs PeakChanged = new(nameof(Peak));
    private static readonly PropertyChangedEventArgs AvailabilityChanged = new(nameof(HasPeak));
    private static readonly PropertyChangedEventArgs ActivityChanged = new(nameof(Activity));
    private int? peak;
    protected Func<string, string> Translate { get; } = translate;
    public bool HasPeak => peak.HasValue;
    public int Peak => peak ?? 0;
    public string Activity => peak switch
    {
        > 0 => string.Format(Translate("MixerPeak"), peak),
        0 => Translate("MixerSilent"),
        _ => Translate("MixerNoMeter")
    };

    public void SetPeak(int? value)
    {
        if (peak == value)
            return;
        var availabilityChanged = peak.HasValue != value.HasValue;
        peak = value;
        PropertyChanged?.Invoke(this, PeakChanged);
        if (availabilityChanged)
            PropertyChanged?.Invoke(this, AvailabilityChanged);
        PropertyChanged?.Invoke(this, ActivityChanged);
    }

    protected void Changed(string? property) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}

internal sealed class MixerSessionRow(MixerViewModel owner, Func<string, string> translate, AudioSessionKey key)
    : MixerControlRow(owner, translate)
{
    public AudioSessionKey Key { get; } = key;
    public AudioSessionTarget? LastTarget { get; private set; }
    public string Endpoint { get; private set; } = "";
    public string Process { get; private set; } = "";
    public string State { get; private set; } = "";
    public string Identifiers { get; private set; } = "";

    public void Update(AudioSession session, string endpoint, string process, string state, string identifiers)
    {
        Endpoint = endpoint;
        Process = process;
        State = state;
        Identifiers = identifiers;
        if (session.ControlTarget is { } target && LastTarget != target)
        {
            LastTarget = target;
            ClearResult();
        }
        var available = session.State != AudioStreamState.Expired && !session.ProcessExited;
        UpdateControl(session.ControlTarget is { } current ? [current] : [],
            (available ? session.VolumePercent : null, false), (available ? session.IsMuted : null, false),
            $"{process} · {endpoint}");
    }
}

internal sealed class MixerGroupRow(MixerViewModel owner, Func<string, string> translate) : MixerControlRow(owner, translate)
{
    public ItemEditor? Editor { get; init; }
    public string OriginalName { get; set; } = "";
    public string Glyph => Editor is { Glyph.Length: > 0 } ? Editor.Glyph : "♪";
    public MixerRoutingRow? Routing { get; init; }
    private AudioSessionGroup? group;
    private ReadOnlyMemory<byte> iconBytes;
    public bool IsExpanded { get; set; }
    public string Name { get; private set; } = "";
    public string Endpoints { get; private set; } = "";
    public string Scope { get; private set; } = "";
    public string DetailsLabel => Translate("MixerSessionDetails");
    public string DetailsAccessName => string.Format(Translate("AudioControlName"), DetailsLabel, Name);
    public string State { get; private set; } = "";
    public string Count { get; private set; } = "";
    private BitmapSource? nativeIcon;
    public BitmapSource? Icon => Editor is { Icon: not ItemIcon.Automatic } ? null : nativeIcon;
    public StableRows<MixerSessionRow> Sessions { get; } = [];

    public void Update(AudioSessionGroup model, string name, IReadOnlyList<MixerSessionRow> sessions,
        Func<AudioSession, string> endpointName, bool filtered)
    {
        group = model;
        Name = name;
        Endpoints = string.Join(", ", model.Sessions.Select(endpointName).Distinct());
        var state = model.State;
        var eligible = model.Sessions.Where(session => session.ControlTarget.HasValue).ToArray();
        var observed = eligible.Length > 0 ? eligible : model.Sessions
            .Where(session => session.State != AudioStreamState.Expired && !session.ProcessExited).ToArray();
        var summary = model with { Sessions = observed };
        Scope = filtered && eligible.Length > 0 ? string.Format(Translate("MixerFilteredScope"), eligible.Length) : "";
        State = state.IsMixed ? Translate("MixerMixedState") : Translate($"MixerSession{state.Value}");
        Count = sessions.Count > 1 ? string.Format(Translate("MixerCount"), sessions.Count) : "";
        Sessions.Update(sessions);
        var bytes = model.Sessions.Select(session => session.Application?.Icon ?? default)
            .FirstOrDefault(candidate => !candidate.IsEmpty);
        if (!iconBytes.Equals(bytes))
        {
            iconBytes = bytes;
            nativeIcon = DecodeIcon(bytes);
        }

        UpdateControl(eligible.Select(session => session.ControlTarget!.Value).ToArray(), summary.Volume, summary.Mute, name);
    }

    public void UpdatePeaks(IReadOnlyDictionary<AudioSessionKey, int> values)
    {
        SetPeak(group?.Peak(values));
        foreach (var session in Sessions)
            session.SetPeak(values.TryGetValue(session.Key, out var peak) ? peak : null);
    }

    internal static BitmapSource? DecodeIcon(ReadOnlyMemory<byte> bytes)
    {
        if (bytes.IsEmpty)
            return null;

        try
        {
            using var stream = new MemoryStream(bytes.ToArray());
            var bitmap = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception error) when (error is FileFormatException or IOException or NotSupportedException)
        {
            return null;
        }
    }
}
