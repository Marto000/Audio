using System.Buffers.Binary;
using System.Diagnostics;
using AudioControl.App;
using AudioControl.Audio;
using AudioControl.Core;
using Xunit.Abstractions;

namespace AudioControl.Tests;

public sealed class MicrophoneTests(ITestOutputHelper output)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    private static readonly MicrophoneFormat Pcm16 = new(48000, 1, 16, 16, false);

    [Theory]
    [InlineData(16, 16)]
    [InlineData(24, 24)]
    [InlineData(32, 32)]
    [InlineData(32, 24)]
    public void SignedPcmPreservesFullScaleAndValidBits(int bits, int valid)
    {
        var format = new MicrophoneFormat(44100, 1, bits, valid, false);
        var data = new byte[2 * format.FrameBytes];
        data[format.FrameBytes - 1] = 128;
        data[^1] = 64;
        var signal = new MicrophoneSignal(format, 2);
        signal.Measure(data, new(2, data.Length));
        var result = signal.Publish(default, TimeSpan.Zero);
        Assert.Equal(1, result.Peak);
        Assert.Equal(Math.Sqrt(0.625), result.Rms, 10);
        Assert.True(result.Clipped);
        Assert.Equal(2, result.Received);
    }

    [Fact]
    public void PositiveIntegerFullScaleAlsoClips()
    {
        var signal = new MicrophoneSignal(Pcm16, 1);
        signal.Measure([255, 127], new(1, 2));
        Assert.True(signal.Publish(default, default).Clipped);
    }

    [Fact]
    public void FloatStereoSanitizesNonFiniteSamplesAndCountsSilenceAndLostFrames()
    {
        var format = new MicrophoneFormat(48000, 2, 32, 32, true);
        var data = new byte[16];
        BinaryPrimitives.WriteSingleLittleEndian(data, float.NaN);
        BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(4), float.PositiveInfinity);
        BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(8), -1.25f);
        BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(12), 0.5f);
        var signal = new MicrophoneSignal(format, 2);
        signal.Measure(data, new(2, data.Length, Occupied: 2));
        signal.Measure([], new(1, 0, Silent: true));
        signal.Measure(data, new(1, 7));
        signal.Measure(data, new(3, 24, Discontinuity: true));
        var snapshot = signal.Publish(default, default);
        Assert.Equal(1.25, snapshot.Peak);
        Assert.Equal(Math.Sqrt(1.8125 / 6), snapshot.Rms, 10);
        Assert.True(snapshot.Clipped);
        Assert.Equal(7, snapshot.Received);
        Assert.Equal(4, snapshot.Dropped);
        Assert.Equal(1, snapshot.Discontinuities);
        Assert.Equal(2, snapshot.Occupied);
        Assert.Equal(2, snapshot.Capacity);
        var next = signal.Publish(default, default);
        Assert.Equal(7, next.Received);
        Assert.Equal(0, next.Peak);
    }

    [Theory]
    [InlineData(false, 16, 16, false)]
    [InlineData(false, 24, 24, false)]
    [InlineData(false, 32, 32, true)]
    [InlineData(true, 32, 24, false)]
    [InlineData(true, 32, 32, true)]
    public void ParsesWaveFormats(bool extensible, int bits, int valid, bool floating)
    {
        var data = Wave(extensible, bits, valid, floating);
        Assert.Equal(new MicrophoneFormat(48000, 2, bits, valid, floating, extensible ? 3u : 0u),
            WindowsMicrophoneBackend.ParseFormat(data));
    }

    [Theory]
    [InlineData(2, 3)]
    [InlineData(5, 0)]
    [InlineData(8, 1)]
    [InlineData(12, 0)]
    [InlineData(14, 8)]
    [InlineData(16, 21)]
    [InlineData(18, 33)]
    [InlineData(20, 1)]
    [InlineData(24, 7)]
    public void RejectsMalformedExtensibleFormats(int offset, byte invalid)
    {
        var data = Wave(true, 32, 24, false);
        data[offset] = invalid;
        Assert.Throws<MicrophoneFailure>(() => WindowsMicrophoneBackend.ParseFormat(data));
    }

    [Fact]
    public void RejectsTruncatedFormat() =>
        Assert.Throws<MicrophoneFailure>(() => WindowsMicrophoneBackend.ParseFormat(Wave(true, 32, 24, false).AsSpan(0, 39)));

    [Fact]
    public void RequiresExactValidationArgumentAndManualSelection()
    {
        var backend = new Backend();
        Assert.False(MicrophoneEngine.ValidationRequested(["--validate-duplication", "--disable-routing"]));
        Assert.True(MicrophoneEngine.ValidationRequested(["--validate-microphone", "--disable-routing"]));
        Assert.False(MicrophoneEngine.ValidationRequested(["--validate-microphone=1"]));
        var engine = new MicrophoneEngine(false, backend);
        Assert.False(engine.Start("test"));
        engine = new MicrophoneEngine(true, backend);
        Assert.False(engine.Start(" "));
        Assert.Equal(MicrophoneError.Unavailable, engine.Snapshot.Error);
        engine.SetSuspended(true);
        Assert.False(engine.Start("test"));
        engine.SetSuspended(false);
        Assert.Equal(0, backend.Opens);
    }

    [Fact]
    public Task DesktopSelectionNeverStartsCapture() => AudioEndpointViewModelTests.OnDispatcher(async dispatcher =>
    {
        var backend = new Backend();
        var engine = new MicrophoneEngine(false, backend);
        var vm = new MicrophoneViewModel(engine, key => key, dispatcher);
        vm.SetEndpoints(new([new("mic", "Input", AudioDirection.Input, AudioDeviceState.Active, 0, null, null),
            new("out", "Output", AudioDirection.Output, AudioDeviceState.Active, 0, null, null)]));
        vm.Selected = Assert.Single(vm.Endpoints);
        Assert.False(vm.Start.CanExecute(null));
        Assert.Equal(0, backend.Opens);
        await vm.CloseAsync();
    });

    [Fact]
    public async Task PublishesMetricsAndPreventsDuplicateStartsUntilStopped()
    {
        var backend = new Backend();
        var engine = new MicrophoneEngine(true, backend);
        try
        {
            Assert.True(engine.Start("test"));
            Assert.False(engine.Start("other"));
            await WaitFor(() => engine.Snapshot.Received > 0);
            var active = engine.Snapshot;
            Assert.Equal(MicrophoneState.Capturing, active.State);
            Assert.Equal(Pcm16, active.Format);
            Assert.Equal(0.5, active.Peak);
            Assert.Equal(0.5, active.Rms);
            Assert.Equal(0, active.Dropped);
            engine.Stop();
            await WaitFor(() => !engine.Snapshot.ResourcesInUse);
            Assert.Equal(MicrophoneState.Idle, engine.Snapshot.State);
            Assert.Equal(1, backend.Releases);
            Assert.Equal(1, backend.LeaseReleases);
        }
        finally { await engine.CloseAsync().WaitAsync(Timeout); }
        Assert.False(engine.Start("test"));
    }

    [Fact]
    public async Task SuspendCancelsPreparationAndResumeRequiresNewManualStart()
    {
        using var release = new ManualResetEventSlim();
        var backend = new Backend { OpenGate = release };
        var engine = new MicrophoneEngine(true, backend);
        try
        {
            Assert.True(engine.Start("test"));
            await WaitFor(() => Volatile.Read(ref backend.Opens) == 1);
            engine.SetSuspended(true);
            Assert.Equal(MicrophoneState.Stopping, engine.Snapshot.State);
            release.Set();
            await WaitFor(() => !engine.Snapshot.ResourcesInUse);
            Assert.Equal(0, backend.Starts);
            Assert.Equal(1, backend.Releases);
            Assert.Equal(1, backend.LeaseReleases);
            engine.SetSuspended(false);
            Assert.Equal(1, backend.Opens);
            Assert.True(engine.Start("test"));
            await WaitFor(() => engine.Snapshot.State == MicrophoneState.Capturing);
            engine.SetSuspended(true);
            await WaitFor(() => engine.Snapshot.State == MicrophoneState.Idle);
            engine.SetSuspended(false);
            Assert.Equal(2, backend.Opens);
        }
        finally
        {
            release.Set();
            await engine.CloseAsync().WaitAsync(Timeout);
        }
    }

    [Fact]
    public async Task CloseKeepsOwnershipWhileNativeReleaseIsPending()
    {
        using var release = new ManualResetEventSlim();
        var backend = new Backend { ReleaseGate = release };
        var engine = new MicrophoneEngine(true, backend, TimeSpan.FromMilliseconds(250));
        try
        {
            Assert.True(engine.Start("test"));
            await WaitFor(() => engine.Snapshot.State == MicrophoneState.Capturing);
            var close = engine.CloseAsync();
            await WaitFor(() => engine.Snapshot.State == MicrophoneState.ReleasePending);
            Assert.False(close.IsCompleted);
            Assert.Equal(0, backend.LeaseReleases);
            Assert.False(engine.Start("test"));
            release.Set();
            await close.WaitAsync(Timeout);
            Assert.Equal(MicrophoneState.Idle, engine.Snapshot.State);
            Assert.Equal(1, backend.LeaseReleases);
        }
        finally
        {
            release.Set();
            await engine.CloseAsync().WaitAsync(Timeout);
        }
    }

    [Fact]
    public async Task WatchdogPreventsLateStartWhenPreparationDoesNotReturn()
    {
        using var release = new ManualResetEventSlim();
        var backend = new Backend { OpenGate = release };
        var engine = new MicrophoneEngine(true, backend, TimeSpan.FromMilliseconds(250));
        try
        {
            Assert.True(engine.Start("test"));
            await WaitFor(() => engine.Snapshot.State == MicrophoneState.ReleasePending);
            Assert.Equal(MicrophoneError.TimedOut, engine.Snapshot.Error);
            Assert.False(engine.Start("other"));
            release.Set();
            await WaitFor(() => engine.Snapshot.State == MicrophoneState.Error);
            Assert.Equal(0, backend.Starts);
            Assert.Equal(1, backend.Releases);
        }
        finally
        {
            release.Set();
            await engine.CloseAsync().WaitAsync(Timeout);
        }
    }

    [Fact]
    public void LosingPowerNotificationsDisablesCapture()
    {
        var backend = new Backend();
        var engine = new MicrophoneEngine(true, backend);
        engine.DisableAfterPowerNotificationFailure();
        Assert.False(engine.Enabled);
        Assert.False(engine.Start("test"));
        Assert.Equal(MicrophoneError.PowerNotificationsUnavailable, engine.Snapshot.Error);
        Assert.Equal(0, backend.Opens);
    }

    [Theory]
    [InlineData(MicrophoneError.AccessDenied, false)]
    [InlineData(MicrophoneError.Disabled, false)]
    [InlineData(MicrophoneError.Unavailable, false)]
    [InlineData(MicrophoneError.InitializationFailed, false)]
    [InlineData(MicrophoneError.FormatChanged, true)]
    [InlineData(MicrophoneError.Unavailable, true)]
    [InlineData(MicrophoneError.CaptureFailed, true)]
    public async Task ErrorsAreSanitizedAndCanBeRecoveredManually(MicrophoneError error, bool duringRead)
    {
        var backend = new Backend { Failure = error, FailRead = duringRead };
        var engine = new MicrophoneEngine(true, backend);
        try
        {
            Assert.True(engine.Start("test"));
            await WaitFor(() => engine.Snapshot.State == MicrophoneState.Error);
            Assert.Equal(error, engine.Snapshot.Error);
            Assert.Equal(17, engine.Snapshot.Code);
            Assert.Equal(duringRead ? 1 : 0, backend.Releases);
            Assert.Equal(1, backend.LeaseReleases);
            backend.Failure = MicrophoneError.None;
            Assert.True(engine.Start("test"));
            await WaitFor(() => engine.Snapshot.State == MicrophoneState.Capturing);
        }
        finally { await engine.CloseAsync().WaitAsync(Timeout); }
    }

    [Fact]
    public async Task NativeCapacityLimitRejectsOversizeBeforeStarting()
    {
        var backend = new Backend { Capacity = MicrophoneEngine.MaximumFrames + 1 };
        var engine = new MicrophoneEngine(true, backend);
        try
        {
            Assert.True(engine.Start("test"));
            await WaitFor(() => engine.Snapshot.State == MicrophoneState.Error);
            Assert.Equal(MicrophoneError.UnsupportedFormat, engine.Snapshot.Error);
            Assert.Equal(0, backend.Starts);
            Assert.Equal(1, backend.Releases);
        }
        finally { await engine.CloseAsync().WaitAsync(Timeout); }
    }

    [Fact]
    public async Task WindowsLeaseExcludesOnlyAnotherMicrophoneSession()
    {
        var backend = new Backend { TestLease = $@"Local\AudioControl.Tests.{Guid.NewGuid():N}" };
        var first = new MicrophoneEngine(true, backend);
        var second = new MicrophoneEngine(true, backend);
        try
        {
            Assert.True(first.Start("test"));
            await WaitFor(() => first.Snapshot.State == MicrophoneState.Capturing);
            Assert.True(second.Start("test"));
            await WaitFor(() => second.Snapshot.State == MicrophoneState.Error);
            Assert.Equal(MicrophoneError.Busy, second.Snapshot.Error);
            Assert.Equal(1, backend.Opens);
            await first.CloseAsync().WaitAsync(Timeout);
            Assert.True(second.Start("test"));
            await WaitFor(() => second.Snapshot.State == MicrophoneState.Capturing);
        }
        finally { await Task.WhenAll(first.CloseAsync(), second.CloseAsync()).WaitAsync(Timeout); }
    }

    [Fact]
    public async Task SyntheticSignalsAndOneHundredCaptureCycles()
    {
        using var process = Process.GetCurrentProcess();
        string Sample()
        {
            process.Refresh();
            return FormattableString.Invariant(
                $"CPU {process.TotalProcessorTime.TotalMilliseconds:F2} ms, residente {process.WorkingSet64 / 1048576d:F2} MiB, privada {process.PrivateMemorySize64 / 1048576d:F2} MiB, hilos {process.Threads.Count}, handles {process.HandleCount}");
        }

        output.WriteLine("Inicio del proceso de pruebas: " + Sample());
        const int frames = 480;
        var samples = new byte[frames * 4];
        var signal = new MicrophoneSignal(new(48000, 1, 32, 32, true), frames);
        var random = new Random(42);
        Func<int, float>[] waves =
        [
            _ => 0, i => 0.5f * MathF.Sin(i * 2 * MathF.PI / 48),
            i => i == 0 ? 1 : 0, _ => 1.25f, _ => (float)(random.NextDouble() - 0.5)
        ];
        double maxMilliseconds = 0;
        for (var wave = 0; wave < waves.Length; wave++)
        {
            for (var i = 0; i < frames; i++)
                BinaryPrimitives.WriteSingleLittleEndian(samples.AsSpan(i * 4), waves[wave](i));
            for (var i = 0; i < 1000; i++)
                signal.Measure(samples, new(frames, samples.Length, Occupied: frames));
            var metrics = signal.Publish(default, TimeSpan.Zero);
            Assert.Equal(frames, metrics.Occupied);
            Assert.Equal(0, metrics.Dropped);
            Assert.Equal(wave is 2 or 3, metrics.Clipped);
            if (wave == 0) Assert.Equal(0, metrics.Rms);
            if (wave == 1) Assert.Equal(0.5 / Math.Sqrt(2), metrics.Rms, 6);
            if (wave == 2) Assert.Equal(1 / Math.Sqrt(frames), metrics.Rms, 10);
            if (wave == 3) Assert.Equal(1.25, metrics.Rms);
            if (wave == 4) Assert.InRange(metrics.Rms, 0.26, 0.31);
            maxMilliseconds = Math.Max(maxMilliseconds, metrics.ProcessingMilliseconds);
        }

        var backend = new Backend();
        var engine = new MicrophoneEngine(true, backend);
        try
        {
            for (var i = 0; i < 100; i++)
            {
                var readsBefore = Volatile.Read(ref backend.Reads);
                backend.FailRead = true;
                backend.Failure = i % 10 == 0 ? MicrophoneError.CaptureFailed : MicrophoneError.None;
                Assert.True(engine.Start("synthetic"));
                if (backend.Failure == MicrophoneError.None)
                {
                    await WaitFor(() => Volatile.Read(ref backend.Reads) > readsBefore && engine.Snapshot.State == MicrophoneState.Capturing);
                    engine.Stop();
                }
                await WaitFor(() => !engine.Snapshot.ResourcesInUse);
            }
            Assert.Equal(100, backend.Opens);
            Assert.Equal(100, backend.Starts);
            Assert.Equal(100, backend.Releases);
            Assert.Equal(100, backend.LeaseReleases);
        }
        finally { await engine.CloseAsync().WaitAsync(Timeout); }

        output.WriteLine("Final del proceso de pruebas: " + Sample());
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        output.WriteLine("Después de GC explícita (solo medición de pruebas): " + Sample());
        output.WriteLine(FormattableString.Invariant(
            $"2.400.000 tramas, pico de ocupación {frames}/{frames}, 0 descartes, máximo por lote de 1.000 paquetes {maxMilliseconds:F3} ms"));
    }

    [Fact]
    public void CaptureClockDistinguishesRealGapsFromInvalidPositions()
    {
        var clock = new MicrophoneContinuity();
        Assert.False(clock.Observe(2500, 480, false));
        Assert.False(clock.Observe(2980, 240, false));
        Assert.True(clock.Observe(3300, 480, false));
        Assert.True(clock.Observe(0, 480, false));
        Assert.False(clock.Observe(3570, 480, true));
        Assert.False(clock.Observe(5000, 480, false));
        Assert.False(clock.Observe(ulong.MaxValue, 480, false));
        Assert.False(clock.Observe(500, 480, false));
    }

    [Theory]
    [InlineData(AudioDeviceState.Disconnected)]
    [InlineData(AudioDeviceState.Disabled)]
    [InlineData(AudioDeviceState.NotPresent)]
    [InlineData(null)]
    public Task DeviceLossReleasesAndReconnectionNeverReopens(AudioDeviceState? state) =>
        AudioEndpointViewModelTests.OnDispatcher(async dispatcher =>
        {
            var backend = new Backend();
            var engine = new MicrophoneEngine(true, backend);
            var view = new MicrophoneViewModel(engine, key => key, dispatcher);
            var mic = new AudioDevice("mic", "Input", AudioDirection.Input, AudioDeviceState.Active, 0, null, null);
            try
            {
                view.SetEndpoints(new([mic, mic with { Id = "MIC" }]));
                view.Selected = Assert.Single(view.Endpoints);
                Assert.False(view.Start.CanExecute(null));
                view.SetEndpoints(new([mic]));
                view.Start.Execute(null);
                await WaitFor(() => engine.Snapshot.State == MicrophoneState.Capturing);
                view.SetEndpoints(new([], AudioReadIssues.PartialData));
                Assert.Equal(MicrophoneState.Capturing, engine.Snapshot.State);
                view.SetEndpoints(new(state is null ? [] : [mic with { State = state.Value }]));
                await WaitFor(() => !engine.Snapshot.ResourcesInUse);
                view.Refresh();
                Assert.Equal("MicrophoneRecovery", view.Recovery);
                Assert.Equal(1, backend.Releases);
                Assert.Equal(1, backend.LeaseReleases);
                view.SetEndpoints(new([mic]));
                Assert.Equal(1, backend.Opens);
                view.Selected = Assert.Single(view.Endpoints);
                view.Start.Execute(null);
                await WaitFor(() => engine.Snapshot.State == MicrophoneState.Capturing);
            }
            finally { await view.CloseAsync().WaitAsync(Timeout); }
            Assert.Equal(2, backend.Releases);
            Assert.Equal(2, backend.LeaseReleases);
            Assert.False(view.Start.CanExecute(null));
            Assert.False(view.ShowActivity);
        });

    [Fact]
    public async Task RepeatedMalformedPacketsCannotKeepCaptureAliveAndBuffersAreErased()
    {
        var backend = new Backend { Malformed = true };
        var engine = new MicrophoneEngine(true, backend, TimeSpan.FromMilliseconds(250));
        try
        {
            Assert.True(engine.Start("test"));
            await WaitFor(() => engine.Snapshot.State == MicrophoneState.Error);
            Assert.Equal(MicrophoneError.TimedOut, engine.Snapshot.Error);
            Assert.True(engine.Snapshot.Dropped > 0);
            Assert.Equal(1, backend.LeaseReleases);
            Assert.Equal(1, backend.Releases);
            Assert.NotNull(backend.LastBuffer);
            Assert.All(backend.LastBuffer, value => Assert.Equal(0, value));
        }
        finally { await engine.CloseAsync().WaitAsync(Timeout); }
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        var start = Stopwatch.GetTimestamp();
        while (!condition())
        {
            Assert.True(Stopwatch.GetElapsedTime(start) < Timeout, "Timed out waiting for the capture worker.");
            await Task.Delay(5);
        }
    }

    private static byte[] Wave(bool extensible, int bits, int valid, bool floating)
    {
        var data = new byte[extensible ? 40 : 18];
        BinaryPrimitives.WriteUInt16LittleEndian(data, extensible ? (ushort)0xfffe : floating ? (ushort)3 : (ushort)1);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(2), 2);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), 48000);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(8), 48000 * bits / 4);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(12), (ushort)(bits / 4));
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(14), (ushort)bits);
        if (extensible)
        {
            data[16] = 22;
            data[18] = (byte)valid;
            data[20] = 3;
            new Guid(floating ? "00000003-0000-0010-8000-00AA00389B71" : "00000001-0000-0010-8000-00AA00389B71")
                .TryWriteBytes(data.AsSpan(24));
        }
        return data;
    }

    private sealed class Backend : IMicrophoneBackend
    {
        public int Opens, Starts, Reads, Releases, LeaseReleases;
        public bool Malformed { get; init; }
        public byte[]? LastBuffer;
        public string? TestLease { get; init; }
        public bool FailRead { get; set; }
        public MicrophoneError Failure { get; set; }
        public int Capacity { get; init; } = 8;
        public ManualResetEventSlim? OpenGate { get; init; }
        public ManualResetEventSlim? ReleaseGate { get; init; }

        public IDisposable Acquire() => TestLease is { } name
            ? new WindowsMicrophoneBackend.Lease(name)
            : new Cleanup(() => Interlocked.Increment(ref LeaseReleases));

        public IMicrophoneStream Open(string endpointId, CancellationToken cancellation)
        {
            Interlocked.Increment(ref Opens);
            if (OpenGate is not null && !OpenGate.Wait(Timeout))
                throw new TimeoutException();
            if (!FailRead && Failure != MicrophoneError.None)
                throw new MicrophoneFailure(Failure, 17);
            return new Stream(this);
        }

        private sealed class Stream(Backend owner) : IMicrophoneStream
        {
            private bool hasPacket;
            public MicrophoneFormat Format => Pcm16;
            public int Capacity => owner.Capacity;
            public void Start(CancellationToken cancellation) => Interlocked.Increment(ref owner.Starts);
            public void Wait(CancellationToken cancellation)
            {
                _ = cancellation.WaitHandle.WaitOne(5);
                hasPacket = true;
            }
            public MicrophonePacket Read(byte[] buffer)
            {
                if (owner.FailRead && owner.Failure != MicrophoneError.None)
                    throw new MicrophoneFailure(owner.Failure, 17);
                if (!hasPacket)
                    return default;
                hasPacket = false;
                BinaryPrimitives.WriteInt16LittleEndian(buffer, 16384);
                Interlocked.Increment(ref owner.Reads);
                owner.LastBuffer = buffer;
                return new(1, owner.Malformed ? 1 : 2, Occupied: 1);
            }
            public void Dispose()
            {
                if (owner.ReleaseGate is not null && !owner.ReleaseGate.Wait(Timeout))
                    throw new TimeoutException();
                Interlocked.Increment(ref owner.Releases);
            }
        }

        private sealed class Cleanup(Action release) : IDisposable
        {
            public void Dispose() => release();
        }
    }
}
