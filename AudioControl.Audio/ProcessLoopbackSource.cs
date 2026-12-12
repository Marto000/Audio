using AudioControl.Core;

namespace AudioControl.Audio;

internal interface IProcessLoopbackAdapter
{
    bool IsSupported { get; }
    IDuplicationCapture Open(uint processId, CancellationToken token);
}

internal sealed class ProcessLoopbackSource(ProcessLoopbackCatalog catalog, IProcessLoopbackGuard guard,
    IProcessLoopbackAdapter adapter)
{
    public bool IsSupported => adapter.IsSupported;

    public IDuplicationCapture Open(ProcessLoopbackIdentity selected, Func<IReadOnlySet<string>> destinations, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!IsSupported)
            throw new DuplicationFailure(DuplicationError.ProcessUnsupported);
        if (!catalog.Matches(selected))
            throw new DuplicationFailure(DuplicationError.ProcessIdentityChanged);

        IProcessLoopbackLease lease;
        try { lease = guard.Open(selected) ?? throw new DuplicationFailure(DuplicationError.ProcessIdentityChanged); }
        catch (UnauthorizedAccessException failure) { throw new DuplicationFailure(DuplicationError.AccessDenied, failure); }
        IDuplicationCapture? stream = null;
        try
        {
            Validate(lease, catalog, destinations, selected);
            stream = adapter.Open(selected.ProcessId, token);
            token.ThrowIfCancellationRequested();
            if (!catalog.Matches(selected))
                throw new DuplicationFailure(DuplicationError.ProcessIdentityChanged);
            Validate(lease, catalog, destinations, selected);
            return new ProcessCapture(stream, lease, catalog, destinations, selected);
        }
        catch
        {
            try { stream?.Dispose(); }
            finally { lease.Dispose(); }
            throw;
        }
    }

    private static IReadOnlySet<uint> Validate(IProcessLoopbackLease lease, ProcessLoopbackCatalog catalog,
        Func<IReadOnlySet<string>> destinations, ProcessLoopbackIdentity selected, IReadOnlySet<uint>? knownTree = null)
    {
        if (!lease.IsCurrent || (knownTree ?? lease.ReadTree()) is not { } tree ||
            (knownTree is null && !lease.IsCurrent) || catalog.HasAmbiguity(selected.ProcessId) ||
            catalog.HasIdentityConflict(selected))
            throw new DuplicationFailure(DuplicationError.ProcessIdentityChanged);
        if (catalog.HasKnownRoute(tree, destinations()))
            throw new DuplicationFailure(DuplicationError.ProcessRouteConflict);
        return tree;
    }

    private sealed class ProcessCapture(IDuplicationCapture stream, IProcessLoopbackLease lease,
        ProcessLoopbackCatalog catalog, Func<IReadOnlySet<string>> destinations, ProcessLoopbackIdentity selected) : IDuplicationCapture
    {
        public DuplicationFormat Format => stream.Format;
        public int Capacity => stream.Capacity;
        private long nextTreeCheck;
        private IReadOnlySet<uint>? knownTree;

        public void Start()
        {
            if (!catalog.Matches(selected))
                throw new DuplicationFailure(DuplicationError.ProcessIdentityChanged);
            knownTree = Validate(lease, catalog, destinations, selected);
            stream.Start();
            nextTreeCheck = Environment.TickCount64 + 1000;
        }

        public void CheckEndpoint()
        {
            // Recheck mixer routes every pass, without enumerating all processes four times a second.
            var refresh = Environment.TickCount64 >= nextTreeCheck;
            knownTree = Validate(lease, catalog, destinations, selected, refresh ? null : knownTree);
            if (refresh)
                nextTreeCheck = Environment.TickCount64 + 1000;
            stream.CheckEndpoint();
        }

        public DuplicationClockSample? ReadClock() => stream.ReadClock();
        public void WaitForPacket(CancellationToken token) => stream.WaitForPacket(token);
        public int Capture(byte[] buffer, out bool silent, out bool discontinuity) =>
            stream.Capture(buffer, out silent, out discontinuity);

        public void Dispose()
        {
            try { stream.Dispose(); }
            finally { lease.Dispose(); }
        }
    }
}
