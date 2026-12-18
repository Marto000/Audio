using AudioControl.Core;

namespace AudioControl.Audio;

internal sealed record DriverRoute(CableDriver Driver, string Capture, string Render);

internal static class DriverRoutePolicy
{
    public static DriverRoute? Evaluate(CableInventory inventory)
    {
        if (!inventory.Complete || inventory.Endpoints.Any(e => string.IsNullOrWhiteSpace(e.Id) ||
                string.IsNullOrWhiteSpace(e.Parent)) ||
            inventory.Endpoints.Select(e => e.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != inventory.Endpoints.Count)
            return null;
        var drivers = inventory.Drivers.Where(d => d.Provider == "AudioControl" &&
            StringComparer.OrdinalIgnoreCase.Equals(d.MatchingId, @"Root\AudioControlVirtual")).ToArray();
        if (drivers is not [var driver] || !driver.CatalogVerified || driver.Version != new Version(1, 0, 0, 0) ||
            !WindowsVirtualCableInventory.IsPublishedInf(driver.Inf) || string.IsNullOrWhiteSpace(driver.Signer) ||
            !driver.Parent.StartsWith(@"ROOT\", StringComparison.OrdinalIgnoreCase))
            return null;
        var family = inventory.Endpoints.Where(e => StringComparer.OrdinalIgnoreCase.Equals(e.Parent, driver.Parent)).ToArray();
        if (family.Length != 2 || family.Any(e => e.State != AudioDeviceState.Active || e.Roles != AudioDeviceRoles.None))
            return null;
        var capture = family.Where(e => e.Flow == AudioDirection.Input).ToArray();
        var render = family.Where(e => e.Flow == AudioDirection.Output).ToArray();
        return capture is [var input] && render is [var output] ? new(driver, input.Id, output.Id) : null;
    }
}

internal sealed class DriverVirtualMicrophoneTransport(Func<IDisposable> reserve, Func<CableInventory> inventory,
    Func<Action, IDisposable> subscribe, Func<CancellationToken, IDriverConnection> connect,
    Func<ulong> localClock, Func<ulong> driverClock) : IVirtualMicrophoneTransport
{
    public DriverVirtualMicrophoneTransport() : this(new WindowsDuplicationBackend().AcquireSession,
        () => WindowsVirtualCableInventory.Read(), revoke => new WindowsEndpointNotifications(revoke),
        token => new DriverPipeClient(token), () => DuplicationTime.Now, DriverPipeClient.Clock) { }

    public bool Proprietary => true;
    public bool WakeOnCaptureBatch => true;
    public IDisposable Reserve() => reserve();

    public IVirtualMicrophoneOutput Open(CancellationToken token)
    {
        var revoked = CancellationTokenSource.CreateLinkedTokenSource(token);
        IDisposable? notifications = null;
        IDriverConnection? connection = null;
        try
        {
            notifications = subscribe(() => { try { _ = revoked.CancelAsync(); } catch (ObjectDisposedException) { } });
            var route = DriverRoutePolicy.Evaluate(inventory()) ??
                throw new VirtualMicrophoneFailure(VirtualMicrophoneError.UnverifiedRoute);
            revoked.Token.ThrowIfCancellationRequested();
            connection = connect(revoked.Token);
            var status = connection.Call(VirtualDriverOperation.Query);
            if (!status.Running || status.Armed || status.Generation != 0)
                throw new VirtualMicrophoneFailure(VirtualMicrophoneError.UnverifiedRoute);
            return new Output(connection, notifications, revoked, token, route, inventory, localClock, driverClock, status);
        }
        catch
        {
            try { connection?.Dispose(); }
            finally
            {
                try { notifications?.Dispose(); }
                finally { revoked.Dispose(); }
            }
            throw;
        }
    }

    private sealed class Output(IDriverConnection connection, IDisposable notifications, CancellationTokenSource revoked,
        CancellationToken stop, DriverRoute route, Func<CableInventory> inventory,
        Func<ulong> localClock, Func<ulong> driverClock, DriverStatus initial) : IVirtualMicrophoneOutput
    {
        private DriverStatus status = initial;
        private readonly ulong instance = initial.Instance;
        private ulong generation, sequence, checkedAt;
        private bool disposed, armed;

        public DuplicationFormat Format => new(48000, 1, 16, 16, PcmEncoding.Integer);
        public int Capacity => 2 * VirtualDriverProtocol.FramesPerPacket;
        public VirtualDriverMetrics? DriverMetrics => new(status.Accepted, status.Published, status.Dropped,
            status.Deficit, status.Rejected, status.Skipped, status.Credits, status.Queued);

        private VirtualMicrophoneFailure Abort(VirtualMicrophoneError error)
        {
            _ = revoked.CancelAsync();
            connection.Dispose();
            return new(error);
        }

        private void CheckConsent()
        {
            stop.ThrowIfCancellationRequested();
            if (revoked.IsCancellationRequested)
                throw Abort(VirtualMicrophoneError.UnverifiedRoute);
            var now = localClock();
            if (armed && (now < checkedAt || now - checkedAt >= VirtualDriverProtocol.RouteLease))
                throw Abort(VirtualMicrophoneError.UnverifiedRoute);
        }

        private DriverStatus Exchange(VirtualDriverOperation op, VirtualDriverMessage msg = default,
            ReadOnlySpan<byte> pcm = default)
        {
            CheckConsent();
            DriverStatus next;
            try { next = connection.Call(op, msg, pcm); }
            catch (Exception) when (stop.IsCancellationRequested) { throw new OperationCanceledException(stop); }
            catch (Exception) when (revoked.IsCancellationRequested) { throw Abort(VirtualMicrophoneError.UnverifiedRoute); }
            catch (VirtualMicrophoneFailure failure) { throw Abort(failure.Error); }
            CheckConsent();
            if (next.Instance != instance || !next.Running || next.Time < status.Time ||
                (armed && (!next.Armed || next.Generation != generation)) || next.Position < status.Position)
                throw Abort(VirtualMicrophoneError.Protocol);
            return status = next;
        }

        public void CheckEndpoint()
        {
            CheckConsent();
            var began = localClock();
            if (DriverRoutePolicy.Evaluate(inventory()) != route)
                throw Abort(VirtualMicrophoneError.UnverifiedRoute);
            CheckConsent();
            var now = localClock();
            if (now < began || now - began >= VirtualDriverProtocol.RouteLease)
                throw Abort(VirtualMicrophoneError.UnverifiedRoute);
            if (armed)
                Exchange(VirtualDriverOperation.RefreshRoute, new(generation, 0, 0, 0));
            checkedAt = began;
        }

        public void Start()
        {
            CheckEndpoint();
            var opened = Exchange(VirtualDriverOperation.Arm);
            if (!opened.Armed || opened.Generation == 0)
                throw Abort(VirtualMicrophoneError.Authorization);
            generation = opened.Generation;
            armed = true;
        }

        public int WritableFrames => Exchange(VirtualDriverOperation.Query).Credits;

        public int GetWritableFrames()
        {
            CheckConsent();
            var now = driverClock();
            // Only our writer spends credits. Consumption can increase them,
            // never decrease them. SUBMIT still checks the live leases and epoch.
            if (armed && status.Credits > 0 && now >= status.Time &&
                now - status.Time <= VirtualDriverProtocol.Period &&
                now < status.RouteUntil && now < status.ProducerUntil)
                return status.Credits;
            return WritableFrames;
        }

        public DuplicationClockSample? ReadClock()
        {
            CheckConsent();
            var native = driverClock();
            var local = localClock();
            if (native < status.Time || native - status.Time > local ||
                native - status.Time >= VirtualDriverProtocol.ProducerLease)
                return null;
            return new(status.Position, 48000, local - (native - status.Time));
        }

        public void Write(byte[] pcm, int frames, bool silent, Func<bool> canCommit)
        {
            // The session uses the timed overload so an old block cannot receive a fresh deadline.
            throw Abort(VirtualMicrophoneError.Protocol);
        }

        public void WriteTimed(byte[] pcm, int frames, bool silent, ulong admission, ulong deadline, Func<bool> canCommit)
        {
            CheckConsent();
            var native = driverClock();
            var local = localClock();
            if (!armed || !canCommit() || admission > local || deadline <= local ||
                local - admission >= VirtualDriverProtocol.MaximumAge || native < local - admission ||
                frames <= 0 || frames > VirtualDriverProtocol.FramesPerPacket ||
                frames > status.Credits || pcm.Length < frames * Format.FrameBytes || sequence == ulong.MaxValue)
                throw Abort(VirtualMicrophoneError.Protocol);
            var nativeAdmission = native - (local - admission);
            // Preserve the shorter of the original committed deadline and the absolute maximum age.
            var remaining = Math.Min(deadline - local, VirtualDriverProtocol.MaximumAge - (local - admission));
            if (native > ulong.MaxValue - remaining || !canCommit())
                throw Abort(VirtualMicrophoneError.Protocol);
            var message = new VirtualDriverMessage(generation, sequence + 1, nativeAdmission,
                native + remaining, frames, silent);
            Exchange(VirtualDriverOperation.Submit, message, silent ? default : pcm.AsSpan(0, frames * Format.FrameBytes));
            ++sequence;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try
            {
                if (armed && !revoked.IsCancellationRequested)
                    try { connection.Call(VirtualDriverOperation.Revoke, new(generation, 0, 0, 0)); }
                    catch (Exception) { /* Disconnect is the fallback revocation. */ }
            }
            finally
            {
                try { connection.Dispose(); }
                finally
                {
                    try { notifications.Dispose(); }
                    finally { revoked.Dispose(); }
                }
            }
        }
    }
}
