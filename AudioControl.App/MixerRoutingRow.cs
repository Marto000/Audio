using System.ComponentModel;
using System.Windows.Input;
using AudioControl.Core;

namespace AudioControl.App;

// Shared by the mixer rows on the UI dispatcher. Only explicit writes need exclusion.
internal sealed class RoutingActivity
{
    internal event Action? Changed;
    internal bool Writing { get; private set; }
    internal string? BlockReason { get; private set; }

    internal void Update(bool duplicating, bool applyingProfile, bool virtualActive = false)
    {
        var reason = virtualActive ? "VirtualMicrophoneRoutingBusy" :
            duplicating ? "RoutingDuplicationActive" : applyingProfile ? "RoutingProfileBusy" : null;
        if (BlockReason == reason)
            return;
        BlockReason = reason;
        Changed?.Invoke();
    }

    internal void SetWriting(bool writing)
    {
        Writing = writing;
        Changed?.Invoke();
    }
}

internal sealed class MixerRoutingRow : INotifyPropertyChanged
{
    private readonly IApplicationRouting routing;
    private readonly Func<string, string> translate;
    private readonly Func<CancellationToken> lifetime;
    private readonly Action<Task> track;
    private readonly Action refresh;
    private readonly UiCommand inspect;
    private readonly UiCommand apply;
    private readonly RoutingActivity activity;
    private RoutingIdentity? identity;
    private bool inventoryComplete;
    private bool stale;
    private int sessionCount;
    private int processCount;
    private RoutingResult? result;
    private string? selectedOutput;
    private string unavailable = "RoutingIdentity";
    private bool pending;
    private bool updating;
    private int generation;
    private long revision;
    private long resultRevision;
    private IReadOnlyList<AudioDevice> outputs = [];
    private bool topologyComplete;
    private IReadOnlyList<string>? liveOutputs;

    public MixerRoutingRow(IApplicationRouting routing, Func<string, string> translate, Func<CancellationToken> lifetime,
        Action<Task> track, Action refresh, RoutingActivity? activity = null)
    {
        this.activity = activity ?? new();
        this.routing = routing;
        this.translate = translate;
        this.lifetime = lifetime;
        this.track = track;
        this.refresh = refresh;
        inspect = new UiCommand(() => track(PerformAsync(RoutingRequestKind.Inspect)), () => CanInspect);
        apply = new UiCommand(() => track(PerformAsync(RoutingRequestKind.Apply)), () => CanApply);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public ICommand Inspect => inspect;
    public ICommand Apply => apply;
    public string InspectLabel => translate("RoutingInspect");
    public string ApplyLabel => translate("RoutingApply");
    public string RouteWarning => translate("ValidationRouting");
    public string OutputLabel => translate("RoutingOutput");
    public bool ShowInspect => identity is not null;
    public bool ShowTrial => routing.TrialEnabled && identity is not null && result?.CanWrite == true;
    public bool CanInspect => ShowInspect && !pending;
    public bool CanSelect => ShowTrial && !pending && !stale && topologyComplete && inventoryComplete &&
        !activity.Writing && activity.BlockReason is null &&
        result is { Status: RoutingStatus.Ready or RoutingStatus.Confirmed, VerifiedPolicy: not null };
    public bool CanApply => CanSelect && selectedOutput is not null && Options.Any(option => option.Id == selectedOutput) &&
        result!.VerifiedPolicy != new RoutingPolicyPair(Destination, Destination);
    private string? Destination => selectedOutput == "" ? null : selectedOutput;
    public IReadOnlyList<MixerEndpointOption> Options { get; private set; } = [];

    public string? SelectedOutput
    {
        get => selectedOutput;
        set
        {
            if (updating || value == selectedOutput)
                return;
            selectedOutput = value;
            Notify();
        }
    }

    public string Status => pending ? translate("RoutingPending") :
        identity is null ? translate(unavailable) :
        stale ? translate("RoutingStale") :
        !inventoryComplete || !topologyComplete ? translate("RoutingInventoryIncomplete") :
        ShowTrial && activity.BlockReason is { } block ? translate(block) :
        ShowTrial && activity.Writing ? translate("RoutingPending") :
        result is null ? "" :
        result.Reason != RoutingReason.None ? translate($"Routing{result.Reason}") :
        result.Status == RoutingStatus.Ready && !result.CanWrite ? translate("RoutingDisabled") :
        result.Status == RoutingStatus.Ready ? "" : translate($"Routing{result.Status}");

    public string Diagnostics
    {
        get
        {
            var counts = string.Format(translate("RoutingCounts"), processCount, sessionCount);
            var codes = result?.Roles?.Where(role => role.HResult.HasValue).Select(role =>
                string.Format(translate("RoutingRoleCode"), RoleLabel(role.Role), role.HResult)) ?? [];
            return string.Join(" · ", new[] { counts }.Concat(codes));
        }
    }

    private string RoleLabel(ApplicationOutputRole role) =>
        translate(role == ApplicationOutputRole.Console ? "RoutingConsole" : "RoutingMultimedia");

    public string Configured => result?.Roles is { Length: > 0 } roles ?
        string.Join(" · ", roles.Select(role => string.Format(translate("RoutingPolicy"),
            RoleLabel(role.Role),
            role.Known ? DescribePolicy(role) : translate("AudioNotAvailable")))) : "";

    private string DescribePolicy(RoutingRoleResult role)
    {
        if (role.EndpointId is null && DefaultEndpoint(role.Role) is { } id)
            return string.Format(translate("RoutingDefaultDevice"), DescribeEndpoint(id));
        return DescribeEndpoint(role.EndpointId);
    }

    private IReadOnlyList<string>? EffectiveEndpoints =>
        !inventoryComplete || !topologyComplete ? null :
        result is null || revision > resultRevision || stale ? liveOutputs : result.EffectiveEndpoints;

    public string Effective => EffectiveEndpoints is { } endpoints ? string.Format(translate("RoutingEffective"),
        endpoints.Count == 0 ? translate("RoutingNoStream") : string.Join(", ", endpoints.Select(DescribeEndpoint))) :
        identity is not null ? translate("RoutingObservationUnknown") : "";

    public string PlaybackHint
    {
        get
        {
            if (stale || result?.VerifiedPolicy is not { } pair)
                return "";
            var console = pair.Console ?? DefaultEndpoint(ApplicationOutputRole.Console);
            var multimedia = pair.Multimedia ?? DefaultEndpoint(ApplicationOutputRole.Multimedia);
            if (pair.Console != pair.Multimedia || console is not null && multimedia is not null && console != multimedia)
                return translate("RoutingSplit");
            if (console is null || multimedia is null || EffectiveEndpoints is not { Count: > 0 } observed ||
                observed.All(id => id == console))
                return "";
            return translate(result.Status == RoutingStatus.Confirmed ? "RoutingRestartPlayback" : "RoutingDiffers");
        }
    }

    private string? DefaultEndpoint(ApplicationOutputRole role)
    {
        if (!topologyComplete)
            return null;
        var flag = role == ApplicationOutputRole.Console ? AudioDeviceRoles.Console : AudioDeviceRoles.Multimedia;
        var matches = outputs.Where(device => device.Direction == AudioDirection.Output &&
            device.State == AudioDeviceState.Active && device.DefaultRoles.HasFlag(flag)).Take(2).ToArray();
        return matches.Length == 1 ? matches[0].Id : null;
    }

    public void Update(IReadOnlyList<AudioSession> fullGroup, IReadOnlyList<AudioDevice> topology, bool complete = true,
        long inventoryRevision = 0, bool inventoryComplete = true)
    {
        if (inventoryRevision < revision && fullGroup.Count != 0)
            return;
        var active = fullGroup.Where(session => !session.ProcessExited && session.State != AudioStreamState.Expired).ToArray();
        var (next, reason) = SelectTarget(active);
        sessionCount = active.Length;
        processCount = active.Where(session => session.ProcessId is > 0).Select(session => session.ProcessId).Distinct().Count();
        unavailable = reason;
        if (identity != next)
        {
            generation++;
            if (!SameProcess(identity, next))
                result = null;
            stale = result is not null;
            selectedOutput = null;
        }
        identity = next;
        outputs = topology;
        topologyComplete = complete;
        this.inventoryComplete = inventoryComplete;
        revision = inventoryRevision;
        liveOutputs = identity is not null && inventoryComplete ? active.Where(session => session.State == AudioStreamState.Active)
            .Select(session => session.Key.EndpointId).Distinct(StringComparer.Ordinal).ToArray() : null;
        if (!complete || !inventoryComplete)
            selectedOutput = null;
        UpdateOptions();
        Notify();
    }

    private void UpdateOptions()
    {
        if (!ShowTrial)
        {
            Options = [];
            selectedOutput = null;
            return;
        }

        var options = new List<MixerEndpointOption> { new("", translate("RoutingDefault")) };
        options.AddRange(outputs.Where(output => output.Direction == AudioDirection.Output && !string.IsNullOrWhiteSpace(output.Id))
            .GroupBy(output => output.Id, StringComparer.Ordinal).Where(group => group.Count() == 1)
            .Select(group => group.First()).Where(output => output.State == AudioDeviceState.Active)
            .Select(output => new MixerEndpointOption(output.Id, string.IsNullOrWhiteSpace(output.Name)
                ? translate("AudioUnnamed") : output.Name)));
        if (!Options.SequenceEqual(options))
            Options = options;
        if (selectedOutput is not null && !Options.Any(option => option.Id == selectedOutput))
            selectedOutput = null;
    }

    internal static (RoutingIdentity? Target, string Reason) SelectTarget(IReadOnlyList<AudioSession> sessions)
    {
        if (sessions.Any(session => session.IsMultiProcess) || sessions.Select(session => session.ProcessId).Distinct().Count() > 1)
            return (null, "RoutingAmbiguous");
        if (sessions.Count == 0 || sessions.Any(session => session.IsSystemSound))
            return (null, "RoutingIdentity");
        if (sessions.Any(session => session.Application?.Key.StartsWith("app:", StringComparison.Ordinal) == true))
            return (null, "RoutingAppModel");
        if (sessions.DistinctBy(session => session.Key).Count() != sessions.Count)
            return (null, "RoutingAmbiguous");
        if (!sessions.All(session => session.Application?.Key.StartsWith("exe:", StringComparison.Ordinal) == true))
            return (null, "RoutingAppUnsupported");

        var candidates = sessions.Select(RoutingIdentity.FromSession).ToArray();
        var first = candidates.OrderBy(item => item?.Session.EndpointId, StringComparer.Ordinal)
            .ThenBy(item => item?.Session.InstanceKey, StringComparer.Ordinal).First();
        return first is not null && candidates.All(candidate => SameProcess(first, candidate))
            ? (first, "") : (null, "RoutingIdentity");
    }

    private async Task PerformAsync(RoutingRequestKind kind)
    {
        if (identity is not { } target)
            return;

        var token = lifetime();
        var request = kind == RoutingRequestKind.Inspect ? new RoutingRequest(kind, target) :
            new(kind, target, Destination, result?.VerifiedPolicy);
        var current = generation;
        var startedAt = revision;
        pending = true;
        if (kind == RoutingRequestKind.Apply)
            activity.SetWriting(true);
        Notify();
        try
        {
            var update = await routing.ExecuteAsync(request, token);
            if (current != generation || token.IsCancellationRequested)
                return;

            result = update;
            stale = false;
            resultRevision = startedAt;
            UpdateOptions();
            var policy = update.VerifiedPolicy;
            var destination = policy is not null && policy.Console == policy.Multimedia ? policy.Console ?? "" : null;
            selectedOutput = Options.Any(item => item.Id == destination) ? destination : null;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (error is InvalidOperationException or System.IO.IOException)
        {
            if (current == generation && !token.IsCancellationRequested)
            {
                stale = false;
                result = new(RoutingStatus.Failed);
                UpdateOptions();
            }
        }
        finally
        {
            if (kind == RoutingRequestKind.Apply)
            {
                activity.SetWriting(false);
                if (!token.IsCancellationRequested)
                    refresh();
            }
            pending = false;
            Notify();
        }
    }

    private string DescribeEndpoint(string? id)
    {
        var endpoint = RoutingEndpoint.Resolve(id, outputs, topologyComplete);
        if (endpoint.State == RoutingEndpointState.Default)
            return translate("RoutingDefault");
        if (endpoint.State == RoutingEndpointState.Available)
            return string.IsNullOrWhiteSpace(endpoint.Name) ? translate("AudioUnnamed") : endpoint.Name;

        var status = translate($"RoutingEndpoint{endpoint.State}");
        return string.IsNullOrWhiteSpace(endpoint.Name) ? status : $"{endpoint.Name} · {status}";
    }

    private static bool SameProcess(RoutingIdentity? left, RoutingIdentity? right) => left is null ? right is null :
        right is not null && left.ProcessId == right.ProcessId && left.Creation == right.Creation &&
        left.ExecutableHash == right.ExecutableHash;

    internal void Notify()
    {
        updating = true;
        try
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
            inspect.UpdateAvailability();
            apply.UpdateAvailability();
        }
        finally { updating = false; }
    }
}
