using System.ComponentModel;
using System.Windows.Input;
using AudioControl.Core;

namespace AudioControl.App;

internal sealed class MixerRoutingRow : INotifyPropertyChanged
{
    private readonly IApplicationRouting routing;
    private readonly Func<string, string> translate;
    private readonly Func<CancellationToken> lifetime;
    private readonly Action<Task> track;
    private readonly Action refresh;
    private readonly UiCommand inspect;
    private readonly UiCommand apply;
    private RoutingIdentity? identity;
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
        Action<Task> track, Action refresh)
    {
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
    public string OutputLabel => translate("RoutingOutput");
    public bool ShowInspect => identity is not null;
    public bool ShowTrial => routing.TrialEnabled && identity is not null && result?.CanWrite == true;
    public bool CanInspect => ShowInspect && !pending;
    public bool CanSelect => identity is not null && !pending && routing.TrialEnabled &&
        result is { CanWrite: true, VerifiedPolicy: not null };
    public bool CanApply => CanSelect && selectedOutput is not null && Options.Any(option => option.Id == selectedOutput);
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
        result is null ? "" :
        result.Reason != RoutingReason.None ? translate($"Routing{result.Reason}") :
        result.Status == RoutingStatus.Ready && !result.CanWrite ? translate("RoutingDisabled") :
        result.Status == RoutingStatus.Ready ? "" : translate($"Routing{result.Status}");

    public string Configured => result?.Roles is { Length: > 0 } roles ?
        string.Join(" · ", roles.Select(role => string.Format(translate("RoutingPolicy"),
            translate(role.Role == ApplicationOutputRole.Console ? "RoutingConsole" : "RoutingMultimedia"),
            role.Known ? DescribeEndpoint(role.EndpointId) : translate("AudioNotAvailable")))) : "";

    private IReadOnlyList<string>? EffectiveEndpoints =>
        result is null || revision > resultRevision ? liveOutputs : result.EffectiveEndpoints;

    public string Effective => EffectiveEndpoints is { } endpoints ? string.Format(translate("RoutingEffective"),
        endpoints.Count == 0 ? translate("RoutingNoStream") : string.Join(", ", endpoints.Select(DescribeEndpoint))) : "";

    public string PlaybackHint => result is { Status: RoutingStatus.Confirmed or RoutingStatus.Partial, Roles: { } roles } &&
        EffectiveEndpoints is { Count: > 0 } observed &&
        roles.Any(role => role.Confirmed && (role.EndpointId ?? DefaultEndpoint(role.Role)) is { } desired &&
            observed.Any(id => id != desired)) ? translate("RoutingRestartPlayback") : "";

    private string? DefaultEndpoint(ApplicationOutputRole role)
    {
        var flag = role == ApplicationOutputRole.Console ? AudioDeviceRoles.Console : AudioDeviceRoles.Multimedia;
        return outputs.FirstOrDefault(device => device.State == AudioDeviceState.Active && device.DefaultRoles.HasFlag(flag))?.Id;
    }

    public void Update(IReadOnlyList<AudioSession> fullGroup, IReadOnlyList<AudioDevice> topology, bool complete = true,
        long inventoryRevision = 0, bool inventoryComplete = true)
    {
        var active = fullGroup.Where(session => !session.ProcessExited && session.State != AudioStreamState.Expired).ToArray();
        var (next, reason) = SelectTarget(active);
        unavailable = reason;
        if (!SameProcess(identity, next))
        {
            generation++;
            result = null;
            selectedOutput = null;
        }
        identity = next;
        outputs = topology;
        topologyComplete = complete;
        if (inventoryRevision >= revision)
        {
            revision = inventoryRevision;
            liveOutputs = identity is not null && inventoryComplete ? active.Where(session => session.State == AudioStreamState.Active)
                .Select(session => session.Key.EndpointId).Distinct(StringComparer.Ordinal).ToArray() : null;
        }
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
        options.AddRange(outputs.Where(output => output.State == AudioDeviceState.Active)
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
        if (!sessions.All(session => session.Application?.Key.StartsWith("exe:", StringComparison.Ordinal) == true))
            return (null, "RoutingAppUnsupported");

        var first = RoutingIdentity.FromSession(sessions[0]);
        return first is not null && sessions.All(session => SameProcess(first, RoutingIdentity.FromSession(session)))
            ? (first, "") : (null, "RoutingIdentity");
    }

    private async Task PerformAsync(RoutingRequestKind kind)
    {
        if (identity is not { } target)
            return;

        var token = lifetime();
        var request = kind == RoutingRequestKind.Inspect ? new RoutingRequest(kind, target) :
            new(kind, target, selectedOutput == "" ? null : selectedOutput, result?.VerifiedPolicy);
        var current = generation;
        pending = true;
        Notify();
        try
        {
            var update = await routing.ExecuteAsync(request, token);
            if (current != generation || token.IsCancellationRequested)
                return;

            result = update;
            resultRevision = revision;
            UpdateOptions();
            var policy = update.VerifiedPolicy;
            var destination = policy is not null && policy.Console == policy.Multimedia ? policy.Console ?? "" : null;
            selectedOutput = Options.Any(item => item.Id == destination) ? destination : null;
            if (kind == RoutingRequestKind.Apply)
                refresh();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (error is InvalidOperationException or System.IO.IOException)
        {
            if (current == generation && !token.IsCancellationRequested)
                result = new(RoutingStatus.Failed);
        }
        finally
        {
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

    private void Notify()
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
