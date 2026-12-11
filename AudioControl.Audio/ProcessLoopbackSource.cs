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
            Validate(lease, catalog, destinations, selected.ProcessId);
            stream = adapter.Open(selected.ProcessId, token);
            token.ThrowIfCancellationRequested();
            if (!catalog.Matches(selected))
                throw new DuplicationFailure(DuplicationError.ProcessIdentityChanged);
            Validate(lease, catalog, destinations, selected.ProcessId);
            return new ProcessCapture(stream, lease, catalog, destinations, selected);
        }
        catch
        {
            try { stream?.Dispose(); }
            finally { lease.Dispose(); }
            throw;
        }
    }

    private static void Validate(IProcessLoopbackLease lease, ProcessLoopbackCatalog catalog, Func<IReadOnlySet<string>> destinations,
        uint processId)
    {
        if (catalog.HasAmbiguity(processId) || !lease.IsCurrent || lease.ReadTree() is not { } tree || !lease.IsCurrent)
            throw new DuplicationFailure(DuplicationError.ProcessIdentityChanged);
        if (catalog.HasKnownRoute(tree, destinations()))
            throw new DuplicationFailure(DuplicationError.ProcessRouteConflict);
    }

    private sealed class ProcessCapture(IDuplicationCapture stream, IProcessLoopbackLease lease,
        ProcessLoopbackCatalog catalog, Func<IReadOnlySet<string>> destinations, ProcessLoopbackIdentity selected) : IDuplicationCapture
    {
        public DuplicationFormat Format => stream.Format;
        public int Capacity => stream.Capacity;
        private long nextTreeCheck;

        public void Start()
        {
            if (!catalog.Matches(selected))
                throw new DuplicationFailure(DuplicationError.ProcessIdentityChanged);
            Validate(lease, catalog, destinations, selected.ProcessId);
            stream.Start();
            nextTreeCheck = Environment.TickCount64 + 1000;
        }

        public void CheckEndpoint()
        {
            if (!lease.IsCurrent || catalog.HasIdentityConflict(selected))
                throw new DuplicationFailure(DuplicationError.ProcessIdentityChanged);
            if (Environment.TickCount64 >= nextTreeCheck)
            {
                Validate(lease, catalog, destinations, selected.ProcessId);
                nextTreeCheck = Environment.TickCount64 + 1000;
            }
            stream.CheckEndpoint();
        }

        public DuplicationClockSample? ReadClock() => stream.ReadClock();
        public int Capture(byte[] buffer, out bool silent, out bool discontinuity) =>
            stream.Capture(buffer, out silent, out discontinuity);

        public void Dispose()
        {
            try { stream.Dispose(); }
            finally { lease.Dispose(); }
        }
    }
}
