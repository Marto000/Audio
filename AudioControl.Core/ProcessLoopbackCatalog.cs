namespace AudioControl.Core;

public enum ProcessLoopbackEligibility { Ready, Unattributed, Packaged, Ambiguous, Unavailable, OwnProcess }

public sealed record ProcessLoopbackIdentity(uint ProcessId, long CreationTime, string ExecutableKey,
    AudioSessionKey Session, string InstanceId);

public sealed record ProcessLoopbackCandidate(AudioSession Session, ProcessLoopbackIdentity? Identity,
    ProcessLoopbackEligibility Eligibility);

public sealed class ProcessLoopbackCatalog(uint ownProcessId)
{
    private AudioSessionInventory inventory = new([]);
    public AudioSessionInventory Inventory => Volatile.Read(ref inventory);
    public void Publish(AudioSessionInventory value) => Volatile.Write(ref inventory, value);

    public static bool IsOwnExecutable(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        return name.Equals("AudioControl", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("AudioControl.App", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("AudioControl.RoutingProbe", StringComparison.OrdinalIgnoreCase);
    }

    public ProcessLoopbackCandidate Classify(AudioSession session)
    {
        var key = session.Application?.Key;
        var eligibility = session.ProcessId == ownProcessId ||
            (key?.StartsWith("exe:", StringComparison.Ordinal) == true && IsOwnExecutable(key[4..]))
            ? ProcessLoopbackEligibility.OwnProcess
            : session.IsSystemSound || session.IsMultiProcess ? ProcessLoopbackEligibility.Ambiguous
            : session.ProcessExited || session.State is AudioStreamState.Expired or AudioStreamState.Unknown
                ? ProcessLoopbackEligibility.Unavailable
            : key?.StartsWith("app:", StringComparison.Ordinal) == true ? ProcessLoopbackEligibility.Packaged
            : key?.StartsWith("exe:", StringComparison.Ordinal) != true ||
                session.ProcessId is not > 0 || session.ProcessCreation is not > 0 ||
                string.IsNullOrWhiteSpace(session.InstanceId) ? ProcessLoopbackEligibility.Unattributed
            : ProcessLoopbackEligibility.Ready;
        return new(session, eligibility == ProcessLoopbackEligibility.Ready
            ? new(session.ProcessId!.Value, session.ProcessCreation!.Value, key!, session.Key, session.InstanceId!)
            : null, eligibility);
    }

    public bool Matches(ProcessLoopbackIdentity identity)
    {
        var current = Inventory;
        return current.Sessions.Any(session => session.Key == identity.Session && Classify(session).Identity == identity) &&
            !HasAmbiguity(current, identity.ProcessId) && !HasIdentityConflict(current, identity);
    }

    public bool HasIdentityConflict(ProcessLoopbackIdentity identity) => HasIdentityConflict(Inventory, identity);

    private static bool HasIdentityConflict(AudioSessionInventory inventory, ProcessLoopbackIdentity identity) =>
        inventory.Sessions.Any(session =>
        session.ProcessId == identity.ProcessId && !session.ProcessExited && session.State != AudioStreamState.Expired &&
        (session.ProcessCreation is long creation && creation != identity.CreationTime ||
            session.Application?.Key is string key && !StringComparer.Ordinal.Equals(key, identity.ExecutableKey)));

    public bool HasAmbiguity(uint processId) => HasAmbiguity(Inventory, processId);

    private static bool HasAmbiguity(AudioSessionInventory value, uint processId) => value.Sessions.Any(session =>
        session.ProcessId == processId && session.IsMultiProcess && session.State != AudioStreamState.Expired && !session.ProcessExited);

    public static bool IsOutsideOwnAncestry(uint root, long rootCreation, uint ownProcess,
        IReadOnlyDictionary<uint, uint> parents, Func<uint, long?> readCreation)
    {
        var visited = new HashSet<uint>();
        var cursor = ownProcess;
        var childCreation = long.MaxValue;
        while (visited.Add(cursor) && cursor != root && readCreation(cursor) is long creation && creation <= childCreation)
        {
            // Every ancestor of this process existed before it. This also handles a vanished launcher
            // when the selected process is newer than the last verified link.
            if (creation < rootCreation)
                return true;
            if (!parents.TryGetValue(cursor, out var parent))
                return false;
            if (parent == 0)
                return true;
            childCreation = creation;
            cursor = parent;
        }
        return false;
    }

    public static IReadOnlySet<uint>? ResolveTree(uint root, uint ownProcess, IReadOnlyDictionary<uint, uint> parents)
    {
        if (!parents.ContainsKey(root) || !parents.ContainsKey(ownProcess) || root == ownProcess)
            return null;

        var edges = parents.ToLookup(item => item.Value, item => item.Key);
        var descendants = new HashSet<uint> { root };
        var pending = new Queue<uint>();
        pending.Enqueue(root);
        while (pending.TryDequeue(out var pid))
        {
            foreach (var child in edges[pid])
            {
                // A stale parent PID can conservatively add a candidate or reject a cyclic graph.
                if (child == ownProcess || !descendants.Add(child))
                    return null;
                pending.Enqueue(child);
            }
        }

        return descendants;
    }

    public bool HasKnownRoute(IReadOnlySet<uint> tree, IReadOnlySet<string> endpoints) =>
        Inventory.Sessions.Any(session => session is { State: not AudioStreamState.Expired, ProcessId: uint pid, ProcessExited: false } &&
            tree.Contains(pid) && endpoints.Contains(session.Key.EndpointId));
}

public interface IProcessLoopbackLease : IDisposable
{
    bool IsCurrent { get; }
    IReadOnlySet<uint>? ReadTree();
}

public interface IProcessLoopbackGuard
{
    IProcessLoopbackLease? Open(ProcessLoopbackIdentity identity);
}
