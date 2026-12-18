using System.Diagnostics;
using System.Runtime.InteropServices;
using AudioControl.Core;

namespace AudioControl.Audio;

internal interface IVirtualMicrophoneTransport
{
    bool WakeOnCaptureBatch => false;
    bool Proprietary => false;
    IDisposable Reserve();
    IVirtualMicrophoneOutput Open(CancellationToken token);
}

internal interface IVirtualMicrophoneOutput : IDuplicationStream, IDuplicationDeviceClock
{
    int WritableFrames { get; }
    int GetWritableFrames() => WritableFrames;
    VirtualDriverMetrics? DriverMetrics => null;
    void Write(byte[] pcm, int frames, bool silent, Func<bool> canCommit);
    void WriteTimed(byte[] pcm, int frames, bool silent, ulong admission, ulong deadline, Func<bool> canCommit) =>
        Write(pcm, frames, silent, canCommit);
}

internal sealed class VirtualMicrophoneFailure(VirtualMicrophoneError error) : Exception
{
    public VirtualMicrophoneError Error { get; } = error;
}

// The production allowlist is empty. The inventory is supplied independently of the WASAPI client.
internal sealed class WasapiVirtualMicrophoneTransport(CableSelection selection, Func<CableInventory> inventory,
    IDuplicationBackend backend, Func<Action, IDisposable> subscribe,
    Func<CableInventory, CableSelection, VerifiedCable?>? policy = null) : IVirtualMicrophoneTransport
{
    internal WasapiVirtualMicrophoneTransport(CableSelection selection) :
        this(selection, () => WindowsVirtualCableInventory.Read(), new WindowsDuplicationBackend(),
            invalidate => new WindowsEndpointNotifications(invalidate)) { }

    public IDisposable Reserve() => backend.AcquireSession();

    public IVirtualMicrophoneOutput Open(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var consent = new Consent();
        IDisposable notifications;
        try { notifications = subscribe(consent.Revoke); }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or UnauthorizedAccessException)
        {
            throw new VirtualMicrophoneFailure(VirtualMicrophoneError.UnverifiedRoute);
        }

        IDuplicationRender? stream = null;
        try
        {
            consent.Check(token);
            var route = Verify();
            consent.Check(token);
            stream = backend.OpenRender(route.Selection.Render);
            consent.Check(token);
            return new Output(stream, route, Verify, token, consent, notifications);
        }
        catch
        {
            consent.Revoke();
            DisposeRoute(stream, notifications);
            throw;
        }
    }

    private VerifiedCable Verify()
    {
        var current = inventory();
        return (policy is null ? VirtualCablePolicy.Evaluate(current, selection) : policy(current, selection)) ??
            throw new VirtualMicrophoneFailure(VirtualMicrophoneError.UnverifiedRoute);
    }

    private static void DisposeRoute(IDuplicationRender? stream, IDisposable notifications)
    {
        try { stream?.Dispose(); }
        finally { notifications.Dispose(); }
    }

    private sealed class Consent
    {
        private int revoked;
        public bool Revoked => Volatile.Read(ref revoked) != 0;
        public void Revoke() => Interlocked.Exchange(ref revoked, 1);

        public void Check(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (Revoked)
                throw new VirtualMicrophoneFailure(VirtualMicrophoneError.UnverifiedRoute);
        }
    }

    private sealed class Output(IDuplicationRender stream, VerifiedCable route, Func<VerifiedCable> verify,
        CancellationToken token, Consent consent, IDisposable notifications) : IVirtualMicrophoneOutput
    {
        private static readonly TimeSpan MaximumAge = TimeSpan.FromMilliseconds(500);
        private long checkedAt;
        private bool started;
        private bool disposed;

        public DuplicationFormat Format => stream.Format;
        public int Capacity => stream.Capacity;
        public int WritableFrames
        {
            get
            {
                consent.Check(token);
                return stream.WritableFrames;
            }
        }
        public DuplicationClockSample? ReadClock() => stream.ReadClock();

        public void Start()
        {
            CheckEndpoint();
            consent.Check(token);
            stream.Start();
            started = true;
            consent.Check(token);
        }

        // All operations run on the render owner. A failed or expired check ends this
        // authorization even if the device later returns with exactly the same ID.
        public void CheckEndpoint()
        {
            consent.Check(token);
            try
            {
                var now = Stopwatch.GetTimestamp();
                if ((started && Stopwatch.GetElapsedTime(checkedAt) >= MaximumAge) || verify() != route)
                    throw new VirtualMicrophoneFailure(VirtualMicrophoneError.UnverifiedRoute);
                consent.Check(token);
                stream.CheckEndpoint();
                consent.Check(token);
                if (Stopwatch.GetElapsedTime(now) >= MaximumAge ||
                    (started && Stopwatch.GetElapsedTime(checkedAt) >= MaximumAge))
                    throw new VirtualMicrophoneFailure(VirtualMicrophoneError.UnverifiedRoute);
                checkedAt = now;
            }
            catch
            {
                consent.Revoke();
                throw;
            }
        }

        private bool Authorized => started && !consent.Revoked && !token.IsCancellationRequested &&
            Stopwatch.GetElapsedTime(checkedAt) < MaximumAge;

        public void Write(byte[] pcm, int frames, bool silent, Func<bool> canCommit)
        {
            token.ThrowIfCancellationRequested();
            if (!Authorized)
            {
                consent.Revoke();
                throw new VirtualMicrophoneFailure(VirtualMicrophoneError.UnverifiedRoute);
            }
            stream.RenderGuarded(pcm, frames, silent, () => canCommit() && Authorized);
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            consent.Revoke();
            DisposeRoute(stream, notifications);
        }
    }
}

internal sealed class SimulatedVirtualMicrophoneTransport(Func<IDisposable> reserve) : IVirtualMicrophoneTransport
{
    public bool WakeOnCaptureBatch => true;
    public IDisposable Reserve() => reserve();

    public IVirtualMicrophoneOutput Open(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return new Output();
    }

    private sealed class Output : IVirtualMicrophoneOutput
    {
        private ulong started;
        private ulong written;
        public DuplicationFormat Format => new(48000, 1, 32, 32, PcmEncoding.Float);
        public int Capacity => 1920;
        public int WritableFrames => Capacity - (int)Math.Min((ulong)Capacity, written - Math.Min(written, Played));

        private ulong Played => (DuplicationTime.Now - started) * (ulong)Format.SampleRate / DuplicationTime.UnitsPerSecond;

        public void Start() => started = DuplicationTime.Now;
        public void CheckEndpoint() { }
        public DuplicationClockSample? ReadClock()
        {
            var now = DuplicationTime.Now;
            return new((now - started) * (ulong)Format.SampleRate / DuplicationTime.UnitsPerSecond,
                (ulong)Format.SampleRate, now);
        }
        public void Write(byte[] pcm, int frames, bool silent, Func<bool> canCommit) =>
            written = Math.Max(Played, written) + (ulong)frames;
        public void Dispose() { }
    }
}

internal interface ISyntheticEchoSource { IDuplicationCapture? EchoReference { get; } }

internal sealed class SyntheticMicrophoneBackend(Func<IDisposable> reserve, bool pairedEcho = false) : IMicrophoneBackend
{
    internal const string SourceId = "synthetic";
    public IDisposable Acquire() => reserve();

    public IMicrophoneStream Open(string endpointId, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (endpointId != SourceId)
            throw new MicrophoneFailure(MicrophoneError.Unavailable);
        return new Stream(pairedEcho);
    }

    private sealed class Stream(bool pairedEcho) : IMicrophoneStream, ISyntheticEchoSource
    {
        private static readonly float[] Tone = Enumerable.Range(0, 120)
            .Select(i => 0.05f * MathF.Sin(i * (MathF.Tau / 120))).ToArray();
        private const ulong PacketTicks = DuplicationTime.UnitsPerSecond / 100;
        private ulong next;
        private ulong position;
        private readonly Reference? reference = pairedEcho ? new() : null;
        public IDuplicationCapture? EchoReference => reference;

        public MicrophoneFormat Format => new(48000, 1, 32, 32, true);
        public int Capacity => 480;

        public void Start(CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            next = DuplicationTime.Now + PacketTicks;
        }

        public void Wait(CancellationToken cancellation)
        {
            var now = DuplicationTime.Now;
            if (next > now)
                cancellation.WaitHandle.WaitOne((int)Math.Clamp((next - now + 9999) / 10000, 1UL, 10UL));
        }

        public MicrophonePacket Read(byte[] buffer)
        {
            var now = DuplicationTime.Now;
            if (now < next)
                return default;
            var gap = now - next >= 4 * PacketTicks;
            if (gap)
            {
                position += (now - next) / PacketTicks * (uint)Capacity;
                next = now;
            }

            var clock = new DuplicationClockSample(position, (ulong)Format.SampleRate, next - PacketTicks);
            var samples = MemoryMarshal.Cast<byte, float>(buffer.AsSpan());
            reference?.Prepare(clock, gap);
            var phase = (int)(position % (ulong)Tone.Length);
            for (var i = 0; i < Capacity; i++)
            {
                var absolute = position + (uint)i;
                samples[i] = reference is null ? Tone[phase] :
                    (absolute < 2 * 48000 ? 0 : Tone[phase]) +
                    0.55f * Reference.Noise((long)absolute - 2357);
                if (++phase == Tone.Length)
                    phase = 0;
            }
            next += PacketTicks;
            position += (uint)Capacity;
            return new(Capacity, Capacity * Format.FrameBytes, Discontinuity: gap, Clock: clock);
        }

        public void Dispose() => reference?.Dispose();
    }

    // One deterministic reference packet per synthetic capture packet. No WASAPI,
    // playback, IPC, or hardware audio. The mic includes a known delayed echo.
    private sealed class Reference : IDuplicationCapture
    {
        private DuplicationClockSample clock;
        private bool ready, gap;
        public DuplicationFormat Format => new(48000, 1, 32, 32, PcmEncoding.Float);
        public int Capacity => 480;
        public DuplicationClockSample? ReadClock() => clock;
        public void Prepare(DuplicationClockSample sample, bool discontinuity)
        {
            clock = sample;
            gap = discontinuity;
            ready = true;
        }

        public int Capture(byte[] buffer, out bool silent, out bool discontinuity)
        {
            silent = false;
            discontinuity = gap;
            if (!ready) return 0;
            ready = false;
            var samples = MemoryMarshal.Cast<byte, float>(buffer.AsSpan());
            for (var i = 0; i < Capacity; ++i)
                samples[i] = Noise((long)clock.Position + i);
            return Capacity;
        }

        public static float Noise(long position)
        {
            if (position < 0) return 0;
            var value = unchecked((uint)position + 0x9e3779b9u);
            value = unchecked((value ^ (value >> 16)) * 0x7feb352du);
            value = unchecked((value ^ (value >> 15)) * 0x846ca68bu);
            value ^= value >> 16;
            return ((value & 0xffffu) / 32767.5f - 1) * 0.15f;
        }

        public void Start() { }
        public void CheckEndpoint() { }
        public void Dispose() { ready = false; clock = default; }
    }
}
