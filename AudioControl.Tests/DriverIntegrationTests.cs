using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using AudioControl.Audio;
using AudioControl.Core;
using Xunit.Abstractions;
using static AudioControl.Audio.VirtualDriverProtocol;
using static AudioControl.Audio.VirtualDriverOperation;

namespace AudioControl.Tests;

public sealed class DriverIntegrationTests(ITestOutputHelper output)
{
    internal static readonly CableInventory Inventory = new(true,
        [
            new("capture", @"ROOT\MEDIA\0000", AudioDirection.Input, AudioDeviceState.Active, AudioDeviceRoles.None, "mic"),
            new("render", @"ROOT\MEDIA\0000", AudioDirection.Output, AudioDeviceState.Active, AudioDeviceRoles.None, "render")
        ],
        [new(@"ROOT\MEDIA\0000", "AudioControl", @"Root\AudioControlVirtual", new Version(1, 0, 0, 0), "oem31.inf", "Microsoft", true)]);

    [Fact]
    public Task DriverConsentUsesSyntheticSourceAndRequiresManualReactivation() =>
        AudioEndpointViewModelTests.OnDispatcher(async dispatcher =>
        {
            using var destination = new VirtualMicrophoneSessionTests.Output();
            var fake = new VirtualMicrophoneSessionTests.Transport(destination);
            var driver = new DriverStub(fake);
            var synthetic = new SyntheticMicrophoneBackend(() => new Lease(() => { }), pairedEcho: true);
            var engine = new MicrophoneEngine(true, new ForbiddenCapture(), driver: driver, driverSynthetic: synthetic);
            var view = new AudioControl.App.MicrophoneViewModel(engine, key => key, dispatcher);
            try
            {
                Assert.True(view.ShowDriver);
                Assert.False(view.ShowSimulation);
                view.StartDriver.Execute(null);
                Assert.Equal(0, fake.Opened);
                view.DriverConsent = true;
                Assert.True(view.StartDriver.CanExecute(null));
                view.StartDriver.Execute(null);
                Assert.False(view.DriverConsent);
                await VirtualMicrophoneSessionTests.Until(() => destination.Voice > 0);
                view.Refresh();
                Assert.True(engine.VirtualSnapshot.Proprietary);
                Assert.True(engine.Snapshot.IsSimulation);
                Assert.Equal("VirtualDriverScope", view.Scope);
                Assert.False(view.StartDriver.CanExecute(null));
                engine.SetSimulationSessionLocked(true);
                await VirtualMicrophoneSessionTests.Until(() => !engine.VirtualSnapshot.Active);
                engine.SetSimulationSessionLocked(false);
                view.Refresh();
                Assert.False(view.StartDriver.CanExecute(null));
                Assert.Equal(1, fake.Opened);
            }
            finally { await view.CloseAsync().WaitAsync(VirtualMicrophoneSessionTests.Timeout); }
        });

    private sealed class ForbiddenCapture : IMicrophoneBackend
    {
        public IDisposable Acquire() => throw new InvalidOperationException("Hardware capture forbidden.");
        public IMicrophoneStream Open(string endpointId, CancellationToken cancellation) =>
            throw new InvalidOperationException("Hardware capture forbidden.");
    }
    private sealed class DriverStub(VirtualMicrophoneSessionTests.Transport inner) : IVirtualMicrophoneTransport
    {
        public bool Proprietary => true;
        public IDisposable Reserve() => inner.Reserve();
        public IVirtualMicrophoneOutput Open(CancellationToken token) => inner.Open(token);
    }
    [Fact]
    public void RouteRequiresExactlyTheApprovedIndependentPair()
    {
        Assert.NotNull(DriverRoutePolicy.Evaluate(Inventory));
        Assert.Null(DriverRoutePolicy.Evaluate(Inventory with { Complete = false }));
        Assert.Null(DriverRoutePolicy.Evaluate(Inventory with { Drivers = [Inventory.Drivers[0] with { CatalogVerified = false }] }));
        Assert.Null(DriverRoutePolicy.Evaluate(Inventory with { Endpoints = [.. Inventory.Endpoints, Inventory.Endpoints[0] with { Id = "extra" }] }));
        Assert.Null(DriverRoutePolicy.Evaluate(Inventory with { Endpoints = [Inventory.Endpoints[0], Inventory.Endpoints[1] with { Roles = AudioDeviceRoles.Console }] }));
        Assert.Null(DriverRoutePolicy.Evaluate(Inventory with { Endpoints = [Inventory.Endpoints[0], Inventory.Endpoints[1] with { Flow = AudioDirection.Input }] }));
        Assert.Null(DriverRoutePolicy.Evaluate(Inventory with { Drivers = [Inventory.Drivers[0] with { Version = new Version(1, 0, 0, 1) }] }));
        Assert.False(AudioControl.App.App.ShowVirtualMicrophoneDriver([], false));
        Assert.True(AudioControl.App.App.ShowVirtualMicrophoneDriver(["--validate-virtual-driver"], false));
        Assert.False(AudioControl.App.App.ShowVirtualMicrophoneDriver(["--validate-virtual-driver"], true));
        Assert.True(AudioControl.App.App.SelectFeatures(["--validate-microphone","--validate-virtual-driver"], false, true, false).Microphone);
    }

    [Fact]
    public void StatusAndRefreshWireRejectInvalidLengthsAndFields()
    {
        var request = new byte[MaximumBytes];
        var length = Write(request, new(7, 0, 0, 0));
        Assert.True(TryRead(RefreshRoute, request.AsSpan(0, length), out var decoded));
        Assert.Equal(7UL, decoded.Generation);
        Assert.False(TryRead(RefreshRoute, request.AsSpan(0, length + 1), out _));
        Assert.False(TryRead((VirtualDriverOperation)0x805, request.AsSpan(0, length), out _));
        byte[] response = new byte[StatusBytes];
        BinaryPrimitives.WriteUInt16LittleEndian(response, VirtualDriverProtocol.Version);
        BinaryPrimitives.WriteUInt16LittleEndian(response.AsSpan(2), StatusBytes);
        BinaryPrimitives.WriteUInt64LittleEndian(response.AsSpan(8), 1);
        BinaryPrimitives.WriteUInt64LittleEndian(response.AsSpan(40), 1);
        Assert.True(DriverStatus.TryRead(response, out _));
        for (var n = 0; n < StatusBytes; n++)
            Assert.False(DriverStatus.TryRead(response.AsSpan(0, n), out _));
        BinaryPrimitives.WriteUInt32LittleEndian(response.AsSpan(4), 2);
        Assert.False(DriverStatus.TryRead(response, out _));
        BinaryPrimitives.WriteUInt32LittleEndian(response.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(response.AsSpan(24), 480);
        Assert.False(DriverStatus.TryRead(response, out _));
    }

    [Fact]
    public void BrokerRequiresExactQuotedImageManualStartAndServiceAccount()
    {
        const string path = @"C:\Program Files\AudioControl\VirtualLab\AudioControl.VirtualBroker.exe";
        const string account = @"NT AUTHORITY\LocalService";
        const string image = "\"" + path + "\"";
        Assert.True(DriverPipeClient.MatchesConfiguration(16, 3, image, account, path));
        foreach (var invalid in new[] { null, path, image[1..], image[..^1], image + " args", "\"" + image + "\"" })
            Assert.False(DriverPipeClient.MatchesConfiguration(16, 3, invalid, account, path));
        Assert.False(DriverPipeClient.MatchesConfiguration(16, 2, image, account, path));
        Assert.False(DriverPipeClient.MatchesConfiguration(32, 3, image, account, path));
        Assert.False(DriverPipeClient.MatchesConfiguration(16, 3, image, "LocalSystem", path));
    }

    [Fact]
    public void ArmedStatusRequiresBoundedLeasesAndConsistentSlotCounts()
    {
        var bytes = new byte[StatusBytes];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, VirtualDriverProtocol.Version);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(2), StatusBytes);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), 3);
        void Set(int offset, ulong value) => BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(offset), value);
        Set(8, 1); Set(16, 1); Set(40, 1);
        Set(96, 1 + RouteLease); Set(104, 1 + ProducerLease);
        for (uint credits = 0; credits <= 960; credits += 480)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(24), credits);
            for (uint pending = 0; pending <= 961; pending++)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(28), pending);
                Assert.Equal(pending >= 2 - credits / 480 && pending + credits <= 960,
                    DriverStatus.TryRead(bytes, out _));
            }
        }
        Set(24, 960);
        Assert.True(DriverStatus.TryRead(bytes, out _));
        Set(104, 2 + ProducerLease);
        Assert.False(DriverStatus.TryRead(bytes, out _));
        Set(104, 1 + ProducerLease); Set(96, ulong.MaxValue);
        Assert.False(DriverStatus.TryRead(bytes, out _));
    }

    [Fact]
    public void NativeBrokerAbiSyntheticMarkerAndMeasuredTransport()
    {
        if (NativePath is not { } native) return;
        var samples = new float[1200 * FramesPerPacket];
        samples[50 * FramesPerPacket + 120] = 0.1f;
        var metrics = RelayProcessed(native, samples, gain: true);
        Assert.InRange(metrics.Peak, 3000UL, 6600UL);
        Assert.True(metrics.Nonzero > 0);
        output.WriteLine(metrics.ToString());
    }

    [Fact]
    public void ConnectionProofBindsCounterOperationHeaderAndEntirePcm()
    {
        using var proof = new DriverConnectionProof();
        using var other = new DriverConnectionProof();
        const int length = DriverPipeClient.RequestBytes;
        var buffer = new byte[length + DriverConnectionProof.Bytes];
        var message = new byte[8 + length];
        proof.Append(buffer, 52);
        var key = buffer[52..84];
        try
        {
            other.Append(buffer, 52);
            Assert.False(key.AsSpan().SequenceEqual(buffer.AsSpan(52, 32)));
            for (int i = 0; i < length; i++) buffer[i] = (byte)(i + 1);
            buffer.AsSpan(0, length).CopyTo(message.AsSpan(8));
            for (ulong i = 1; i <= 3; i++)
            {
                BinaryPrimitives.WriteUInt64LittleEndian(message, i);
                proof.Append(buffer, length);
                Assert.Equal(System.Security.Cryptography.HMACSHA256.HashData(key, message), buffer[length..]);
            }
        }
        finally { Array.Clear(buffer); Array.Clear(key); }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(53)]
    [InlineData(int.MaxValue)]
    public void InvalidProofBufferRetiresConnection(int length)
    {
        using var proof = new DriverConnectionProof();
        var bytes = new byte[84];
        Assert.Throws<VirtualMicrophoneFailure>(() => proof.Append(bytes, length));
        Assert.Throws<ObjectDisposedException>(() => proof.Append(bytes, 52));
        Assert.All(bytes, value => Assert.Equal((byte)0, value));
    }

    [Fact]
    public void DriverLatencyAndCallBudgetCompared()
    {
        if (NativePath is not { } native) return;
        var samples = new float[1200 * FramesPerPacket];
        samples[50 * FramesPerPacket + 120] = 0.1f;
        var baselineNative = Environment.GetEnvironmentVariable("AUDIOCONTROL_D7_BASELINE_BROKER") ?? native;
        var warmup = samples.AsSpan(0, 100 * FramesPerPacket).ToArray();
        _ = RelayProcessed(baselineNative, warmup, gain: true, baseline: true);
        _ = RelayProcessed(native, warmup, gain: true);
        RelayMetrics before, after;
        if (Environment.GetEnvironmentVariable("AUDIOCONTROL_D7_REVERSE_BENCHMARK") == "1")
        {
            after = RelayProcessed(native, samples, gain: true);
            before = RelayProcessed(baselineNative, samples, gain: true, baseline: true);
        }
        else
        {
            before = RelayProcessed(baselineNative, samples, gain: true, baseline: true);
            after = RelayProcessed(native, samples, gain: true);
        }
        output.WriteLine($"D6 policy/raw IPC: {before}");
        output.WriteLine($"D7 policy/proved IPC: {after}");
        Assert.Equal(before.Accepted, after.Accepted);
        Assert.Equal(before.Peak, after.Peak);
        Assert.Equal(before.Nonzero, after.Nonzero);
        Assert.True(after.P95Ms <= before.P95Ms - 10);
        Assert.True(after.MaxMs <= before.MaxMs);
        Assert.True(after.Calls < before.Calls);
    }

    [Fact]
    public void CachedCreditsRemainConservativeAndObserveRevocation()
    {
        if (NativePath is not { } native) return;
        ulong now = 1_000_000;
        var events = new EndpointEvents();
        NativeWorkerConnection? worker = null;
        var transport = Transport(events, _ => worker = new(native, () => now), () => now);
        using var stream = transport.Open(CancellationToken.None);
        stream.Start();
        var calls = worker!.Calls;
        Assert.Equal(960, stream.GetWritableFrames());
        Assert.Equal(calls, worker.Calls);
        stream.WriteTimed(new byte[PacketBytes], FramesPerPacket, true, now, now + MaximumAge, () => true);
        calls = worker.Calls;
        now += Period;
        Assert.Equal(480, stream.GetWritableFrames());
        Assert.Equal(calls, worker.Calls);
        now++;
        Assert.Equal(960, stream.GetWritableFrames());
        Assert.Equal(calls + 1, worker.Calls);
        events.Revoke();
        Assert.Throws<VirtualMicrophoneFailure>(() => _ = stream.GetWritableFrames());
    }

    [Fact]
    public void AuthenticatedNativeRelayEndurance()
    {
        if (NativePath is not { } native || Environment.GetEnvironmentVariable("AUDIOCONTROL_D7_RELAY_HOUR") != "1")
            return;
        var samples = new float[FramesPerPacket];
        samples[120] = 0.1f;
        var result = RelayProcessed(native, samples, virtualPackets: 360000);
        Assert.Equal(360000UL * FramesPerPacket, result.Published);
        Assert.Equal(0UL, result.Dropped);
        Assert.InRange(result.MaxMs, 0, 100);
        output.WriteLine($"D7 3600 s virtual authenticated relay: {result}");
    }

    [Fact]
    public void NativeBrokerCrashRequiresFreshConsentAndConnection()
    {
        if (NativePath is not { } native) return;
        ulong now = 1_000_000;
        using var cancel = new CancellationTokenSource();
        var events = new EndpointEvents();
        NativeWorkerConnection? worker = null;
        var transport = Transport(events, token => worker = new(native, () => now), () => now);
        using (var stream = transport.Open(cancel.Token))
        {
            stream.Start();
            Assert.Equal(960, stream.WritableFrames);
            var pcm = Enumerable.Repeat((byte)0x42, PacketBytes).ToArray();
            stream.WriteTimed(pcm, FramesPerPacket, false, now, now + MaximumAge, () => true);
            Assert.Equal(480UL, worker!.Accepted);
            worker.Crash();
            Assert.Throws<VirtualMicrophoneFailure>(() => _ = stream.WritableFrames);
        }
        now += 10 * Period;
        using (var stream = transport.Open(cancel.Token))
        {
            // A new connection can query, but cannot submit without a fresh ARM.
            Assert.Throws<VirtualMicrophoneFailure>(() => stream.WriteTimed(new byte[PacketBytes],
                FramesPerPacket, false, now, now + MaximumAge, () => true));
            Assert.Throws<VirtualMicrophoneFailure>(() => stream.Start());
        }
        using (var stream = transport.Open(cancel.Token))
        {
            stream.Start();
            Assert.Equal(0UL, worker!.Accepted);
            stream.WriteTimed(new byte[PacketBytes], FramesPerPacket, true, now, now + MaximumAge, () => true);
            events.Revoke();
            Assert.ThrowsAny<Exception>(() => _ = stream.WritableFrames);
        }
    }

    [Fact]
    public void NativeBrokerRejectsStaleCommitAndCancelClearsOwner()
    {
        if (NativePath is not { } native) return;
        ulong now = 1_000_000;
        using var cancel = new CancellationTokenSource();
        var events = new EndpointEvents();
        NativeWorkerConnection? worker = null;
        var transport = Transport(events, token => worker = new(native, () => now), () => now);
        using var stream = transport.Open(cancel.Token);
        stream.Start();
        Assert.Throws<VirtualMicrophoneFailure>(() => stream.WriteTimed(new byte[PacketBytes], FramesPerPacket,
            false, now - MaximumAge, now, () => false));
        Assert.Equal(0UL, worker!.Accepted);
        cancel.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => _ = stream.WritableFrames);
    }

    internal static string? NativePath => Environment.GetEnvironmentVariable("AUDIOCONTROL_D5_NATIVE_BROKER");

    private sealed class EndpointEvents
    {
        private Action? revoke;
        public IDisposable Subscribe(Action action) { revoke = action; return new Lease(() => revoke = null); }
        public void Revoke() => revoke?.Invoke();
    }
    private sealed class Lease(Action release) : IDisposable { public void Dispose() => release(); }
    private static DriverVirtualMicrophoneTransport Transport(EndpointEvents events,
        Func<CancellationToken, IDriverConnection> connect, Func<ulong> now) =>
        new(() => new Lease(() => { }), () => Inventory, events.Subscribe, connect, now, now);

    internal static RelayMetrics RelayProcessed(string native, float[] samples, bool gain = false,
        bool baseline = false, int virtualPackets = 0)
    {
        ulong now = 1_000_000;
        var events = new EndpointEvents();
        NativeWorkerConnection? worker = null;
        var transport = Transport(events, _ => worker = new(native, () => now, authenticated: !baseline), () => now);
        using var process = Process.GetCurrentProcess();
        var elapsed = Stopwatch.StartNew();
        var cpu = process.TotalProcessorTime;
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        var source = new DuplicationFormat(48000, 1, 32, 32, PcmEncoding.Float);
        var destination = new DuplicationFormat(48000, 1, 16, 16, PcmEncoding.Integer);
        var buffer = new VirtualMicrophoneBuffer(source, destination, lowLatency: !baseline);
        var pcm = new byte[PacketBytes];
        var sourcePackets = samples.Length / FramesPerPacket;
        var packetCount = virtualPackets == 0 ? sourcePackets : virtualPackets;
        var ages = new List<double>(packetCount);
        ulong expectedPeak = 0, expectedNonzero = 0;
        var sink = new ProcessedSink(buffer, () => now);
        var signal = gain ? new MicrophoneSignal(new(48000, 1, 32, 32, true), FramesPerPacket, sink: sink) : null;
        var settings = MicrophoneProcessingSettings.Default with { ManualGainEnabled = gain, ManualGainDb = 6 };
        using var endpoint = transport.Open(CancellationToken.None);
        endpoint.Start();
        long commitEpoch = 0;
        Func<bool> canCommit = () => buffer.Epoch == commitEpoch;
        for (var i = 0; i < packetCount; ++i)
        {
            now += Period;
            var input = samples.AsSpan((i % sourcePackets) * FramesPerPacket, FramesPerPacket);
            var packet = new MicrophonePacket(FramesPerPacket, FramesPerPacket * 4,
                Clock: new((ulong)i * FramesPerPacket, 48000, now));
            if (signal is null) buffer.Add(input, packet, now);
            else signal.Measure(System.Runtime.InteropServices.MemoryMarshal.AsBytes(input), packet, settings);
            if (i % 25 == 0) endpoint.CheckEndpoint();
            var credits = baseline ? endpoint.WritableFrames : endpoint.GetWritableFrames();
            Assert.InRange(credits, FramesPerPacket, 960);
            var block = buffer.Take(pcm, endpoint.ReadClock(), endpoint.Capacity - credits, now);
            var age = (ulong)Math.Ceiling(block.Metrics.OldestMs * 10000);
            commitEpoch = block.Epoch;
            endpoint.WriteTimed(pcm, FramesPerPacket, block.Silent, now - age, now - age + MaximumAge, canCommit);
            if (!block.Silent)
            {
                ages.Add(block.Metrics.OldestMs + 10);
                for (var offset = 0; offset < pcm.Length; offset += 2)
                {
                    var value = Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(offset)));
                    if (value != 0) expectedNonzero++;
                    expectedPeak = Math.Max(expectedPeak, (ulong)value);
                }
            }
            Assert.Equal(0, block.Metrics.DiscardedSourceFrames);
            Assert.Equal(0, block.Metrics.DiscardedOutputFrames);
        }
        now += Period;
        _ = endpoint.WritableFrames;
        Assert.NotNull(worker);
        Assert.Equal(worker!.Accepted, worker.Published);
        Assert.Equal(0UL, worker.Dropped);
        Assert.Equal(expectedPeak, worker.Peak);
        Assert.Equal(expectedNonzero, worker.Nonzero);
        ages.Sort();
        double percentile(double p) => ages.Count == 0 ? 0 : ages[(int)((ages.Count - 1) * p)];
        var metrics = new RelayMetrics(worker.Accepted, worker.Published, worker.Dropped, worker.Nonzero, worker.Peak,
            percentile(0.5), percentile(0.95), percentile(0.99), ages.Count == 0 ? 0 : ages[^1], elapsed.Elapsed.TotalMilliseconds,
            (process.TotalProcessorTime - cpu).TotalMilliseconds, worker.CpuMilliseconds,
            GC.GetAllocatedBytesForCurrentThread() - allocated, process.WorkingSet64, worker.PeakWorkingSet, worker.Calls);
        signal?.Clear();
        buffer.Clear();
        return metrics;
    }

    private sealed class ProcessedSink(VirtualMicrophoneBuffer queue, Func<ulong> now) : IProcessedAudioSink
    {
        public void Write(ReadOnlySpan<float> samples, MicrophonePacket packet) => queue.Add(samples, packet, now());
        public void Invalidate() => queue.Invalidate();
    }

    internal readonly record struct RelayMetrics(ulong Accepted, ulong Published, ulong Dropped, ulong Nonzero, ulong Peak,
        double P50Ms, double P95Ms, double P99Ms, double MaxMs, double WallMilliseconds, double ManagedCpuMs,
        double NativeCpuMs, long ManagedThreadBytes, long ManagedWorkingSet, long NativePeakWorkingSet, long Calls);

    private sealed class NativeWorkerConnection : IDriverConnection
    {
        private readonly Process process;
        private readonly Stream input, output;
        private readonly Func<ulong> now;
        private readonly byte[] request = new byte[12 + DriverPipeClient.RequestBytes + DriverConnectionProof.Bytes];
        private readonly byte[] reply = new byte[DriverPipeClient.ReplyBytes + 40];
        private bool disposed;
        private readonly DriverConnectionProof? proof;
        public ulong Accepted, Published, Dropped, Nonzero, Peak;
        public long Calls;
        public double CpuMilliseconds => process.TotalProcessorTime.TotalMilliseconds;
        public long PeakWorkingSet => process.PeakWorkingSet64;

        public NativeWorkerConnection(string path, Func<ulong> now, bool authenticated = true)
        {
            this.now = now;
            var info = new ProcessStartInfo(path)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true
            };
            info.ArgumentList.Add(authenticated ? "--worker-proof" : "--worker");
            proof = authenticated ? new DriverConnectionProof() : null;
            process = Process.Start(info) ?? throw new InvalidOperationException("Native test worker did not start.");
            input = process.StandardInput.BaseStream;
            output = process.StandardOutput.BaseStream;
        }
        public DriverStatus Call(VirtualDriverOperation operation, VirtualDriverMessage message = default,
            ReadOnlySpan<byte> pcm = default)
        {
            Calls++;
            try
            {
                BinaryPrimitives.WriteUInt64LittleEndian(request, now());
                var length = Write(request.AsSpan(16), message, pcm);
                BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(12), (uint)operation);
                var body = length + 4;
                if (proof is not null)
                {
                    proof.Append(request.AsSpan(12), body);
                    body += DriverConnectionProof.Bytes;
                }
                BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(8), (uint)body);
                input.Write(request, 0, 12 + body);
                Array.Clear(request);
                input.Flush();
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                output.ReadExactlyAsync(reply, timeout.Token).AsTask().GetAwaiter().GetResult();
                if (BinaryPrimitives.ReadUInt32LittleEndian(reply) != 0 ||
                    !DriverStatus.TryRead(reply.AsSpan(4, StatusBytes), out var status))
                    throw new VirtualMicrophoneFailure(VirtualMicrophoneError.Protocol);
                Nonzero = BinaryPrimitives.ReadUInt64LittleEndian(reply.AsSpan(116));
                Peak = BinaryPrimitives.ReadUInt64LittleEndian(reply.AsSpan(124));
                Accepted = BinaryPrimitives.ReadUInt64LittleEndian(reply.AsSpan(132));
                Published = BinaryPrimitives.ReadUInt64LittleEndian(reply.AsSpan(140));
                Dropped = BinaryPrimitives.ReadUInt64LittleEndian(reply.AsSpan(148));
                return status;
            }
            catch (Exception failure) when (failure is IOException or OperationCanceledException or InvalidOperationException)
            {
                throw new VirtualMicrophoneFailure(VirtualMicrophoneError.BrokerUnavailable);
            }
            finally { Array.Clear(request); Array.Clear(reply); }
        }

        public void Crash() { process.Kill(); process.WaitForExit(); }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            proof?.Dispose();
            try { input.Dispose(); } catch (IOException) when (process.HasExited) { }
            if (!process.WaitForExit(2000)) { process.Kill(); process.WaitForExit(); }
            output.Dispose();
            process.Dispose();
        }
    }
}
