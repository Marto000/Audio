using System.IO;
using AudioControl.Audio;
using AudioControl.Core;
using AudioControl.Infrastructure;

namespace AudioControl.RoutingProbe;

internal readonly record struct IdentityEvidence(ProcessLifetime Lifetime, string? Key, CandidateReason Problem = CandidateReason.None);

internal sealed class ProbeInventory(Action<string, Exception> report, bool verbose = false) : IAudioProcessResolver
{
    private readonly WindowsAudioProcessResolver resolver = new();
    private readonly Dictionary<uint, IdentityEvidence> observed = new();

    public async Task<RoutingInventory> CaptureAsync(CancellationToken token)
    {
        var sessions = new AudioSessionMonitor(this, report);
        var topology = await ReadDevicesAsync(report, token).ConfigureAwait(false);
        sessions.SetEndpoints(topology.Devices.Where(device => device.Direction == AudioDirection.Output &&
            device.State == AudioDeviceState.Active).Select(device => new AudioSessionEndpoint(device.Id, "")).ToArray());

        var inventory = (await FirstAsync(sessions.WatchAsync(token), token).ConfigureAwait(false)).Inventory;
        var complete = (topology.Issues & (AudioReadIssues.Unavailable | AudioReadIssues.PartialData)) == 0 &&
            !inventory.HasErrors;
        var candidates = inventory.Sessions.GroupBy(session => (session.ProcessId, session.IsSystemSound,
                Isolated: !session.IsSystemSound && session.ProcessId.GetValueOrDefault() == 0 ? session.Key : (AudioSessionKey?)null))
            .Select(group =>
            {
                var pid = group.Key.ProcessId.GetValueOrDefault();
                var evidence = observed.TryGetValue(pid, out var captured) ? captured : (IdentityEvidence?)null;
                var current = group.Key.IsSystemSound || pid == 0 ? default :
                    ProbeProcess.Read(pid, details: true);
                return Describe(group.ToArray(), evidence, current, verbose);
            }).ToArray();
        return new(candidates, topology.Devices, complete);
    }

    IAudioProcessObservation? IAudioProcessResolver.Observe(uint pid, Action exited)
    {
        var before = ReadLifetime(pid);
        var result = resolver.Observe(pid, exited);
        var after = ReadLifetime(pid);
        var next = new IdentityEvidence(before, result?.Identity.Key);
        if (before.State != ProcessState.Alive || after.State != ProcessState.Alive)
            next = next with { Problem = CandidateReason.ProcessNotVerified };
        else if (before.Creation != after.Creation)
            next = next with { Problem = CandidateReason.ProcessReused };

        if (observed.TryGetValue(pid, out var previous))
        {
            if (previous.Problem != CandidateReason.None)
                next = previous;
            else if (previous.Lifetime.Creation != before.Creation)
                next = previous with { Problem = CandidateReason.ProcessReused };
            else if (previous.Key != next.Key)
                next = previous with { Problem = CandidateReason.ConflictingIdentity };
        }
        observed[pid] = next;
        return result;
    }

    internal static RoutingCandidate Describe(AudioSession[] sessions, IdentityEvidence? evidence, ProcessSnapshot current, bool verbose)
    {
        var first = sessions[0];
        var pid = first.ProcessId.GetValueOrDefault();
        var active = sessions.Where(session => session.State == AudioStreamState.Active && !session.ProcessExited)
            .Select(session => session.Key.EndpointId).Distinct(StringComparer.Ordinal).ToArray();
        var reason = ReasonFor(sessions, evidence, current.Lifetime, current.Details);
        var eligibility = reason switch
        {
            CandidateReason.None => TargetEligibility.Eligible,
            CandidateReason.SystemSounds or CandidateReason.NoProcessId => TargetEligibility.Unsupported,
            CandidateReason.ProcessExited => TargetEligibility.Exited,
            CandidateReason.ProcessInaccessible => TargetEligibility.Inaccessible,
            _ => TargetEligibility.Ambiguous
        };
        var verified = evidence is { Problem: CandidateReason.None } observed &&
            observed.Lifetime.State == ProcessState.Alive && current.Lifetime.State == ProcessState.Alive &&
            observed.Lifetime.Creation == current.Lifetime.Creation;
        var reportedPidOnly = (reason is CandidateReason.MultiProcessSession or CandidateReason.NoProcessObservation) &&
            evidence is null && current.Lifetime.State == ProcessState.Alive;
        var details = verbose && (verified || reportedPidOnly) ? current.Details : null;
        var kind = first.IsSystemSound ? ApplicationKind.SystemSounds :
            verified ? KindFor(evidence?.Key, current.Details) : ApplicationKind.Unattributed;
        return new(kind, eligibility, pid, evidence?.Lifetime.Creation ?? 0, active,
            reason, details, reportedPidOnly, current.Lifetime.HResult,
            verified && evidence?.Key is { } key ? RoutingIdentity.ExecutableHashFor(key) : null,
            sessions.Where(session => RoutingIdentity.FromSession(session) is not null).Select(session => session.Key).ToArray(),
            verified ? first.Application?.Name : null);
    }

    private static CandidateReason ReasonFor(AudioSession[] sessions, IdentityEvidence? evidence, ProcessLifetime current, ProcessDetails? details)
    {
        if (sessions[0].IsSystemSound)
            return CandidateReason.SystemSounds;
        if (sessions[0].ProcessId.GetValueOrDefault() == 0)
            return CandidateReason.NoProcessId;
        if (current.State == ProcessState.Exited || sessions.All(session => session.ProcessExited || session.State == AudioStreamState.Expired))
            return CandidateReason.ProcessExited;
        if (current.State == ProcessState.Inaccessible)
            return CandidateReason.ProcessInaccessible;
        if (sessions.Any(session => session.IsMultiProcess))
            return CandidateReason.MultiProcessSession;
        if (evidence is not { } observation)
            return CandidateReason.NoProcessObservation;
        if (observation.Problem != CandidateReason.None)
            return observation.Problem;
        if (observation.Lifetime.State != ProcessState.Alive || observation.Lifetime.Creation <= 0)
            return CandidateReason.ProcessNotVerified;
        if (observation.Lifetime.Creation != current.Creation)
            return CandidateReason.ProcessReused;
        if (observation.Key is null)
            return CandidateReason.NoApplicationIdentity;
        if (observation.Key.Length == 0)
            return CandidateReason.SharedHostWithoutAumid;
        if (!observation.Key.StartsWith("app:", StringComparison.Ordinal) &&
            !observation.Key.StartsWith("exe:", StringComparison.Ordinal))
            return CandidateReason.NoStableApplicationIdentity;
        if (sessions.Any(session => session.ProcessId != sessions[0].ProcessId ||
            session.ProcessCreation != observation.Lifetime.Creation || session.ProcessExited ||
            session.State is not (AudioStreamState.Active or AudioStreamState.Inactive) ||
            string.IsNullOrWhiteSpace(session.InstanceId) || session.Key.InstanceKey != "instance:" + session.InstanceId) ||
            sessions.DistinctBy(session => session.Key).Count() != sessions.Length)
            return CandidateReason.InconsistentSession;
        if (sessions.Any(session => session.Application?.Key != observation.Key) ||
            (observation.Key.StartsWith("app:", StringComparison.Ordinal)
                ? string.IsNullOrWhiteSpace(details?.Aumid) || observation.Key != "app:" + details.Aumid
                : details is not { Unpackaged: true, Aumid: null, Package: null } ||
                  details.ImageHash != RoutingIdentity.ExecutableHashFor(observation.Key) ||
                  !string.Equals(Path.GetFileName(observation.Key[4..]), details.Name, StringComparison.OrdinalIgnoreCase)))
            return CandidateReason.ConflictingIdentity;
        return CandidateReason.None;
    }

    private static ApplicationKind KindFor(string? key, ProcessDetails? details)
    {
        if (details?.Package is not null)
            return ApplicationKind.Packaged;
        if (key?.StartsWith("app:", StringComparison.Ordinal) == true)
            return ApplicationKind.Aumid;
        if (key?.StartsWith("exe:", StringComparison.Ordinal) != true)
            return ApplicationKind.Unattributed;
        return Path.GetFileNameWithoutExtension(key[4..]).ToUpperInvariant() switch
        {
            "CHROME" or "MSEDGE" or "FIREFOX" or "BRAVE" or "OPERA" or "VIVALDI" => ApplicationKind.DesktopBrowser,
            _ => ApplicationKind.Win32
        };
    }

    internal static ProcessLifetime ReadLifetime(uint pid) => ProbeProcess.Read(pid).Lifetime;

    internal static Task<AudioDeviceSnapshot> ReadDevicesAsync(Action<string, Exception> report, CancellationToken token) =>
        FirstAsync(new AudioDeviceMonitor(report).WatchAsync(token), token);

    private static async Task<T> FirstAsync<T>(IAsyncEnumerable<T> stream, CancellationToken token)
    {
        await using var updates = stream.GetAsyncEnumerator(token);
        if (!await updates.MoveNextAsync().ConfigureAwait(false))
            throw new InvalidOperationException("The read-only inventory ended before a snapshot was available.");
        return updates.Current;
    }
}
