using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using AudioControl.Audio;
using AudioControl.Core;
using Xunit.Abstractions;
using static AudioControl.Audio.VirtualDriverProtocol;
using static AudioControl.Audio.VirtualDriverOperation;
using static AudioControl.Audio.VirtualDriverResult;

namespace AudioControl.Tests;

public sealed class VirtualDriverModelTests(ITestOutputHelper output)
{
    private sealed class Rig
    {
        public readonly VirtualDriverPeer Authority = new(), Producer = new(), Broker = new(), Consumer = new();
        public readonly VirtualDriverModel Model;
        public readonly byte[] Request = new byte[MaximumBytes], Reply = new byte[StatusBytes],
            Captured = new byte[PacketBytes], Marker = Enumerable.Repeat((byte)0x42, PacketBytes).ToArray();
        public VirtualDriverHandle Writer = null!, Reader = null!;
        public ulong Now = 10_000_000, Generation, Sequence;

        public Rig()
        {
            Model = new(Authority, Producer, Broker, Consumer);
            Model.AdvanceTo(Authority, Now);
        }

        public void Open()
        {
            Reader = Model.OpenConsumer(Consumer)!;
            Writer = Model.OpenProducer(Producer, Broker)!;
            Assert.NotNull(Reader);
            Assert.NotNull(Writer);
        }

        public void Start(CancellationToken token = default)
        {
            Open();
            ArmAttempt(token);
        }

        public void ArmAttempt(CancellationToken token = default)
        {
            Assert.True(Model.Approve(Authority, Writer, Reader));
            Assert.Equal(Ok, Call(Arm, token: token));
            Generation = U64(16);
            Sequence = 0;
            Assert.NotEqual(0UL, Generation);
        }

        public VirtualDriverResult Call(VirtualDriverOperation operation, VirtualDriverMessage message = default,
            ReadOnlySpan<byte> pcm = default, CancellationToken token = default)
        {
            var length = Write(Request, message, pcm);
            return Model.Exchange(Producer, Broker, Writer, operation, Request.AsSpan(0, length), Reply, token);
        }

        public VirtualDriverResult Send(int frames = FramesPerPacket, bool silent = false, ulong? admission = null,
            ReadOnlySpan<byte> pcm = default)
        {
            var stamp = admission ?? Now;
            var result = Call(Submit, new(Generation, Sequence + 1, stamp, stamp + MaximumAge, frames, silent),
                silent ? [] : pcm.IsEmpty ? Marker.AsSpan(0, frames * FrameBytes) : pcm);
            if (result == Ok)
                Sequence++;
            return result;
        }

        public void Tick(ulong periods = 1)
        {
            Now += periods * Period;
            Model.AdvanceTo(Authority, Now);
        }

        public VirtualDriverCapture Read()
        {
            if (Model.ReadCapture(Consumer, Reader, Captured, out var packet) != Ok)
                throw new InvalidOperationException("Capture packet unavailable.");
            return packet;
        }

        public uint U32(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(Reply.AsSpan(offset));
        public ulong U64(int offset) => BinaryPrimitives.ReadUInt64LittleEndian(Reply.AsSpan(offset));
        public bool Armed => (U32(4) & 2) != 0;

        public void AssertSilence()
        {
            Assert.Equal(0, Read().SuppliedFrames);
            Assert.All(Captured, b => Assert.Equal(0, b));
        }
    }

    [Fact]
    public void ConsentAndBothAuthenticatedEndpointsRequired()
    {
        var rig = new Rig();
        var stranger = new VirtualDriverPeer();
        Assert.Null(rig.Model.OpenProducer(stranger, rig.Broker));
        Assert.Null(rig.Model.OpenProducer(rig.Producer, stranger));
        Assert.Null(rig.Model.OpenConsumer(stranger));
        rig.Writer = rig.Model.OpenProducer(rig.Producer, rig.Broker)!;
        Assert.False(rig.Model.Approve(rig.Authority, rig.Writer, new()));
        Assert.Equal(InvalidState, rig.Call(Arm));
        rig.Model.CloseProducer(rig.Producer, rig.Broker, rig.Writer);
        rig.Open();
        Assert.False(rig.Model.Approve(stranger, rig.Writer, rig.Reader));
        Assert.Equal(InvalidState, rig.Call(Arm));
        rig.Model.CloseProducer(rig.Producer, rig.Broker, rig.Writer);
        rig.Writer = rig.Model.OpenProducer(rig.Producer, rig.Broker)!;
        rig.ArmAttempt();
        Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(rig.Reply));
        Assert.Equal(StatusBytes, BinaryPrimitives.ReadUInt16LittleEndian(rig.Reply.AsSpan(2)));
        Assert.True(rig.Armed);
        Assert.NotEqual(0UL, rig.U64(8));
        Assert.Equal(960u, rig.U32(24));
        Assert.Equal(0u, rig.U32(28));
        Assert.Null(rig.Model.OpenProducer(rig.Producer, rig.Broker));
        Assert.Null(rig.Model.OpenConsumer(rig.Consumer));
    }

    [Fact]
    public void WrongCallerBrokerHandleAndAdapterCannotAccessOrRevoke()
    {
        var rig = new Rig();
        rig.Start();
        var other = new Rig();
        other.Start();
        var stranger = new VirtualDriverPeer();
        Assert.Equal(Ok, rig.Send());
        var message = new byte[HeaderBytes];
        Write(message, new(rig.Generation, 0, 0, 0));
        foreach (var (peer, broker, handle) in new[]
        {
            (stranger, rig.Broker, rig.Writer), (rig.Producer, stranger, rig.Writer),
            (rig.Producer, rig.Broker, new VirtualDriverHandle()), (rig.Producer, rig.Broker, other.Writer),
            (rig.Consumer, rig.Broker, rig.Writer)
        })
        {
            Array.Fill(rig.Reply, (byte)0xff);
            Assert.Equal(Denied, rig.Model.Exchange(peer, broker, handle, Revoke, message, rig.Reply));
            Assert.All(rig.Reply, b => Assert.Equal(0, b));
        }
        rig.Model.CloseProducer(stranger, rig.Broker, rig.Writer);
        rig.Model.InvalidateRoute(stranger, rig.Writer);
        rig.Tick();
        Assert.Equal(Denied, rig.Model.ReadCapture(stranger, rig.Reader, rig.Captured, out _));
        Assert.Equal(Denied, rig.Model.ReadCapture(rig.Consumer, other.Reader, rig.Captured, out _));
        Assert.Equal(480, rig.Read().SuppliedFrames);
        Assert.Equal(rig.Marker, rig.Captured);
        other.Tick();
        other.AssertSilence();
    }

    [Fact]
    public void PublicRenderNeverReachesCaptureAndSilenceIsExact()
    {
        var rig = new Rig();
        rig.Open();
        Assert.True(VirtualDriverModel.DiscardRender(Enumerable.Repeat((byte)0x77, 1920).ToArray()));
        Assert.False(VirtualDriverModel.DiscardRender(new byte[3]));
        rig.Tick();
        rig.AssertSilence();
        rig.ArmAttempt();
        Assert.Equal(Ok, rig.Send());
        Assert.True(VirtualDriverModel.DiscardRender(new byte[1920]));
        rig.Tick();
        Assert.Equal(480, rig.Read().SuppliedFrames);
        Assert.Equal(rig.Marker, rig.Captured);
        Assert.Equal(NotReady, rig.Model.ReadCapture(rig.Consumer, rig.Reader, rig.Captured, out _));
        Assert.Equal(Ok, rig.Send(silent: true));
        rig.Tick();
        Assert.Equal(480, rig.Read().SilentFrames);
        Assert.All(rig.Captured, b => Assert.Equal(0, b));
        rig.Tick();
        rig.AssertSilence();
    }

    [Fact]
    public void PartialSlotsAreBoundedAndOverrunRevokesWithoutOverwrite()
    {
        var rig = new Rig();
        rig.Start();
        Assert.Equal(Ok, rig.Send(240));
        Assert.Equal(Ok, rig.Send());
        Assert.Equal(0u, rig.U32(24)); // 720 frames use two reservations.
        Assert.Equal(720u, rig.U32(28));
        rig.Tick();
        Assert.Equal(480, rig.Read().SuppliedFrames);
        Assert.Equal(rig.Marker, rig.Captured);
        Assert.Equal(Ok, rig.Call(Query));
        Assert.Equal(480u, rig.U32(24));
        Assert.Equal(240u, rig.U32(28));
        rig.Tick();
        var partial = rig.Read();
        Assert.Equal(240, partial.SuppliedFrames);
        Assert.Equal(240, partial.SilentFrames);
        Assert.All(rig.Captured[480..], b => Assert.Equal(0, b));
        Assert.Equal(Ok, rig.Send());
        Assert.Equal(Ok, rig.Send());
        Assert.Equal(Full, rig.Send());
        Assert.Equal(Ok, rig.Call(Query));
        Assert.False(rig.Armed);
        Assert.Equal(960UL, rig.U64(64));
        Assert.Equal(480UL, rig.U64(80));
        Assert.Equal(rig.U64(48), rig.U64(56) + rig.U64(64));
        rig.Tick();
        rig.AssertSilence();
    }

    [Theory]
    [InlineData(0)] // replay
    [InlineData(1)] // sequence gap
    [InlineData(2)] // wrong generation
    [InlineData(3)] // future admission
    [InlineData(4)] // expired
    [InlineData(5)] // malformed header
    [InlineData(6)] // incorrect reply length
    public void OwnerProtocolFaultPurgesEarlierAudio(int fault)
    {
        var rig = new Rig();
        rig.Start();
        Assert.Equal(Ok, rig.Send());
        var message = new VirtualDriverMessage(rig.Generation, 2, rig.Now, rig.Now + MaximumAge, 480);
        var result = fault switch
        {
            0 => rig.Call(Submit, message with { Sequence = 1 }, rig.Marker),
            1 => rig.Call(Submit, message with { Sequence = 3 }, rig.Marker),
            2 => rig.Call(Submit, message with { Generation = rig.Generation + 1 }, rig.Marker),
            3 => rig.Call(Submit, message with { Admission = rig.Now + 1 }, rig.Marker),
            4 => rig.Call(Submit, message with { Admission = rig.Now - MaximumAge, Deadline = rig.Now }, rig.Marker),
            5 => rig.Model.Exchange(rig.Producer, rig.Broker, rig.Writer, Submit, [], rig.Reply),
            _ => rig.Model.Exchange(rig.Producer, rig.Broker, rig.Writer, Submit, rig.Request, [])
        };
        Assert.Equal(fault == 4 ? Expired : InvalidMessage, result);
        rig.Tick();
        rig.AssertSilence();
        Assert.False(rig.Model.Approve(rig.Authority, rig.Writer, rig.Reader));
        Assert.Equal(InvalidState, rig.Send());
    }

    [Theory]
    [InlineData(0)] // block's own deadline
    [InlineData(1)] // writer lease
    [InlineData(2)] // route lease despite steady delivery
    [InlineData(3)] // pending approval expires
    public void ExpirationsAreExclusiveAndCannotBeRenewed(int reason)
    {
        var rig = new Rig();
        rig.Open();
        if (reason == 3)
        {
            Assert.True(rig.Model.Approve(rig.Authority, rig.Writer, rig.Reader));
            rig.Tick(50);
            Assert.Equal(InvalidState, rig.Call(Arm));
        }
        else
        {
            rig.ArmAttempt();
            if (reason == 0)
            {
                Assert.Equal(Ok, rig.Send(admission: rig.Now - 9 * Period));
                rig.Tick();
            }
            else if (reason == 1)
            {
                Assert.Equal(Ok, rig.Send());
                rig.Tick(5);
            }
            else
            {
                for (var i = 0; i < 50; i++)
                {
                    Assert.Equal(Ok, rig.Send());
                    rig.Tick();
                    if (i < 49)
                        Assert.Equal(480, rig.Read().SuppliedFrames);
                }
            }
        }
        Assert.False(rig.Model.RefreshRoute(rig.Authority, rig.Writer));
        rig.AssertSilence();
        Assert.Equal(reason == 3 ? InvalidMessage : InvalidState, rig.Send());
    }

    [Fact]
    public void PauseFreezesClockAndResumeRequiresFreshApproval()
    {
        var rig = new Rig();
        rig.Start();
        Assert.Equal(Ok, rig.Send());
        rig.Tick();
        Assert.Equal(480, rig.Read().SuppliedFrames);
        Assert.Equal(Ok, rig.Send());
        Assert.True(rig.Model.SetConsumerRunning(rig.Consumer, rig.Reader, false));
        Assert.Equal(Ok, rig.Call(Query));
        Assert.Equal(480UL, rig.U64(32));
        Assert.Equal(0u, rig.U32(4));
        rig.Tick(70);
        Assert.Equal(NotReady, rig.Model.ReadCapture(rig.Consumer, rig.Reader, rig.Captured, out _));
        Assert.Equal(Ok, rig.Call(Query));
        Assert.Equal(480UL, rig.U64(32));
        Assert.False(rig.Model.Approve(rig.Authority, rig.Writer, rig.Reader));
        Assert.True(rig.Model.SetConsumerRunning(rig.Consumer, rig.Reader, true));
        rig.Tick();
        rig.AssertSilence();
        Assert.Equal(Ok, rig.Call(Query));
        Assert.Equal(960UL, rig.U64(32));
        rig.Model.CloseProducer(rig.Producer, rig.Broker, rig.Writer);
        rig.Writer = rig.Model.OpenProducer(rig.Producer, rig.Broker)!;
        rig.ArmAttempt();
        Assert.Equal(Ok, rig.Send());
        rig.Tick();
        Assert.Equal(480, rig.Read().SuppliedFrames);
    }

    [Theory]
    [InlineData(0)] // explicit stop
    [InlineData(1)] // producer or broker disconnect
    [InlineData(2)] // receiver closes
    [InlineData(3)] // device loss or suspension
    [InlineData(4)] // topology invalidated
    [InlineData(5)] // cancellation token
    [InlineData(6)] // QPC regression
    public void RevocationAndManualRecoveryUseNewGeneration(int reason)
    {
        using var cancellation = new CancellationTokenSource();
        var rig = new Rig();
        rig.Start(cancellation.Token);
        var old = rig.Writer;
        Assert.Equal(Ok, rig.Send());
        switch (reason)
        {
            case 0:
                Assert.Equal(Ok, rig.Call(Revoke, new(rig.Generation, 0, 0, 0)));
                Assert.Equal(Ok, rig.Call(Revoke, new(rig.Generation, 0, 0, 0)));
                break;
            case 1: rig.Model.CloseProducer(rig.Producer, rig.Broker, old); break;
            case 2: rig.Model.CloseConsumer(rig.Consumer, rig.Reader); break;
            case 3: rig.Model.SetAvailable(rig.Authority, false); break;
            case 4: rig.Model.InvalidateRoute(rig.Authority, old); break;
            case 5: cancellation.Cancel(); break;
            case 6: rig.Model.AdvanceTo(rig.Authority, rig.Now - 1); break;
        }
        rig.Tick();
        if (reason is 2 or 3 or 6)
            Assert.Equal(Denied, rig.Model.ReadCapture(rig.Consumer, rig.Reader, rig.Captured, out _));
        else
            rig.AssertSilence();

        rig.Model.CloseProducer(rig.Producer, rig.Broker, old);
        rig.Model.CloseConsumer(rig.Consumer, rig.Reader);
        rig.Model.SetAvailable(rig.Authority, true);
        rig.Open();
        rig.Tick();
        rig.AssertSilence();
        var previous = rig.Generation;
        rig.ArmAttempt();
        Assert.True(rig.Generation > previous);
        rig.Model.InvalidateRoute(rig.Authority, old);
        rig.Model.CloseProducer(rig.Producer, rig.Broker, old);
        Assert.Equal(Denied, rig.Model.Exchange(rig.Producer, rig.Broker, old, Query, [], rig.Reply));
        Assert.Equal(Ok, rig.Send());
        rig.Tick();
        Assert.Equal(480, rig.Read().SuppliedFrames);
    }

    [Fact]
    public void LateWakeAndPacketCounterWrapNeverReplayOldAudio()
    {
        var rig = new Rig();
        rig.Start();
        Assert.Equal(Ok, rig.Send());
        rig.Tick(3);
        rig.AssertSilence();
        Assert.Equal(Ok, rig.Call(Query));
        Assert.Equal(960UL, rig.U64(88));
        Assert.Equal(480UL, rig.U64(64));
        rig.Tick((ulong)uint.MaxValue - 1);
        Assert.Equal(0u, rig.Read().PacketNumber);
        Assert.Equal(Ok, rig.Call(Query));
        Assert.False(rig.Armed);
        Assert.Equal(((ulong)uint.MaxValue + 2) * FramesPerPacket, rig.U64(32));
    }

    [Fact]
    public async Task ConcurrentOpenAndCancellationAreSerialized()
    {
        var rig = new Rig();
        rig.Reader = rig.Model.OpenConsumer(rig.Consumer)!;
        using var barrier = new Barrier(8);
        var opens = Enumerable.Range(0, 8).Select(_ => Task.Factory.StartNew(() =>
        {
            Assert.True(barrier.SignalAndWait(TimeSpan.FromSeconds(10)));
            return rig.Model.OpenProducer(rig.Producer, rig.Broker);
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
        var handles = await Task.WhenAll(opens);
        rig.Writer = Assert.Single(handles.OfType<VirtualDriverHandle>());
        rig.ArmAttempt();
        Assert.Equal(Ok, rig.Send());
        rig.Tick();
        using var start = new ManualResetEventSlim();
        var read = Task.Run(() => { start.Wait(); return rig.Read(); });
        var stop = Task.Run(() => { start.Wait(); rig.Model.InvalidateRoute(rig.Authority, rig.Writer); });
        start.Set();
        var packet = await read;
        await stop;
        Assert.True(packet.SuppliedFrames is 0 or 480);
        rig.Tick();
        rig.AssertSilence();
        Assert.Equal(InvalidState, rig.Send());
    }

    [Fact]
    public async Task SimultaneousSubmissionsCannotShareSequenceOrReplayAfterRevocation()
    {
        var rig = new Rig();
        rig.Start();
        using var start = new ManualResetEventSlim();
        Task<VirtualDriverResult> SubmitOnce() => Task.Run(() =>
        {
            var message = new byte[MaximumBytes];
            Write(message, new(rig.Generation, 1, rig.Now, rig.Now + MaximumAge, FramesPerPacket), rig.Marker);
            start.Wait();
            return rig.Model.Exchange(rig.Producer, rig.Broker, rig.Writer, Submit, message, new byte[StatusBytes]);
        });
        var first = SubmitOnce();
        var second = SubmitOnce();
        start.Set();
        var results = await Task.WhenAll(first, second);
        Assert.Single(results, result => result == Ok);
        Assert.Single(results, result => result == InvalidMessage);
        rig.Tick();
        rig.AssertSilence();
        Assert.Equal(Ok, rig.Call(Query));
        Assert.Equal(480UL, rig.U64(48));
        Assert.Equal(480UL, rig.U64(64));
    }

    [Fact]
    public void ThousandLifecyclesAndCancelledPublicationLeaveNoAudioOrReservations()
    {
        var rig = new Rig();
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        for (var i = 0; i < 1000; i++)
        {
            rig.Start();
            Assert.Equal(Ok, rig.Send());
            Assert.Equal(Cancelled, rig.Call(Submit, new(rig.Generation, 2, rig.Now, rig.Now + MaximumAge, 480),
                rig.Marker, cancelled.Token));
            rig.Tick();
            rig.AssertSilence();
            rig.Model.CloseProducer(rig.Producer, rig.Broker, rig.Writer);
            rig.Model.CloseConsumer(rig.Consumer, rig.Reader);
        }
        rig.Start();
        Assert.Equal(0u, rig.U32(28));
        Assert.Equal(480_000UL, rig.U64(48));
        Assert.Equal(480_000UL, rig.U64(64));
        Assert.Equal(0UL, rig.U64(56));
    }

    private static readonly DuplicationFormat FloatMono = new(48000, 1, 32, 32, PcmEncoding.Float);
    private static readonly DuplicationFormat PcmMono = new(48000, 1, 16, 16, PcmEncoding.Integer);

    private sealed class ProcessedSink : IProcessedAudioSink
    {
        public readonly VirtualMicrophoneBuffer Queue = new(FloatMono, PcmMono);
        public ulong Now;
        public void Write(ReadOnlySpan<float> samples, MicrophonePacket packet) => Queue.Add(samples, packet, Now);
        public void Invalidate() => Queue.Invalidate();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(500)]
    [InlineData(-500)]
    public void StreamsTwoMinutesWithIndependentClocks(int ppm)
    {
        var ages = new double[12000];
        var metrics = Stream(ppm, ages);
        Assert.Equal(0, metrics.DiscardedSourceFrames);
        Assert.Equal(0, metrics.DiscardedOutputFrames);
        Assert.InRange(metrics.DriftPpm!.Value, -ppm - 15, -ppm + 15);
        Assert.InRange(metrics.CorrectionPpm, -1250, 1250);
        Assert.InRange(Percentile(ages, 0.95), 10, 99.9999);
    }

    [Theory]
    [InlineData(2000)]
    [InlineData(-2000)]
    public void ExcessiveDriftRemainsBounded(int ppm)
    {
        var ages = new double[3500];
        var metrics = Stream(ppm, ages);
        Assert.InRange(metrics.DriftPpm!.Value, -ppm - 15, -ppm + 15);
        Assert.InRange(metrics.CorrectionPpm, -1250, 1250);
        Assert.Equal(-Math.Sign(ppm) * 1250d, metrics.CorrectionPpm);
        Assert.All(ages, age => Assert.InRange(age, 0, 99.9999));
    }

    [Fact]
    public void ReportsSimulatedPerformance()
    {
        _ = Stream(0, new double[1000]); // JIT warm-up, outside measurement
        var ages = new double[12000];
        using var process = Process.GetCurrentProcess();
        process.Refresh();
        var privateBefore = process.PrivateMemorySize64;
        var cpu = process.TotalProcessorTime;
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        var wall = Stopwatch.StartNew();
        var metrics = Stream(500, ages);
        wall.Stop();
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        process.Refresh();
        output.WriteLine($"D2 120 s virtuales; edad admisión→lectura p50={Percentile(ages, 0.5):F3} ms " +
            $"p95={Percentile(ages, 0.95):F3} ms p99={Percentile(ages, 0.99):F3} ms; " +
            $"CPU proceso={(process.TotalProcessorTime - cpu).TotalMilliseconds:F1} ms; pared={wall.Elapsed.TotalMilliseconds:F1} ms; " +
            $"asignaciones hilo={allocated} B; memoria privada proceso={process.PrivateMemorySize64} B " +
            $"(delta={process.PrivateMemorySize64 - privateBefore} B); RSS={process.WorkingSet64} B; " +
            $"descartes entrada={metrics.DiscardedSourceFrames}, cola={metrics.DiscardedOutputFrames}; silencio cebado={metrics.SilentOutputFrames}.");
        Assert.InRange(allocated, 1, 200_000);
    }

    [Fact]
    public void SyntheticPostDspMarkerTravelsOnlyThroughPrivateProtocol()
    {
        var rig = new Rig();
        rig.Start();
        var sink = new ProcessedSink();
        var signal = new MicrophoneSignal(new(48000, 1, 32, 32, true), 480, sink: sink);
        var source = new float[480];
        var pcm = new byte[PacketBytes];
        var settings = MicrophoneProcessingSettings.Default with { ManualGainEnabled = true, ManualGainDb = 6 };
        ulong sent = 0, received = 0;
        try
        {
            for (var i = 0; i < 36; i++)
            {
                rig.Tick();
                rig.Read();
                var peak = MemoryMarshal.Cast<byte, short>(rig.Captured).ToArray().Max(Math.Abs);
                if (peak > 100)
                {
                    Assert.Equal(0UL, received);
                    received = rig.Now;
                    Assert.InRange(peak, (short)6500, (short)6600);
                }
                Assert.True(VirtualDriverModel.DiscardRender(new byte[1920]));
                Array.Clear(source);
                if (i == 20)
                {
                    sent = rig.Now;
                    source[120] = 0.1f;
                }
                sink.Now = rig.Now;
                signal.Measure(MemoryMarshal.AsBytes(source.AsSpan()), new(480, 1920), settings);
                var block = sink.Queue.Take(pcm, null, 0, rig.Now);
                Assert.True(rig.Model.RefreshRoute(rig.Authority, rig.Writer));
                Assert.Equal(Ok, rig.Send(silent: block.Silent,
                    admission: rig.Now - (ulong)Math.Round(block.Metrics.OldestMs * 10_000), pcm: pcm));
            }
        }
        finally
        {
            signal.Clear();
            sink.Queue.Clear();
            rig.Model.CloseProducer(rig.Producer, rig.Broker, rig.Writer);
        }
        Assert.Equal(5 * Period, received - sent);
        output.WriteLine("Marcador pos-DSP: 50 ms de admisión hasta lectura virtual, ganancia +6 dB.");
    }

    private static double Percentile(double[] ages, double percentile)
    {
        // Priming is reported separately, so only packets with admitted non-silence are sampled.
        var valid = ages.Where(age => age > 0).Order().ToArray();
        return valid[(int)(percentile * (valid.Length - 1))];
    }

    private static VirtualMicrophoneMetrics Stream(int ppm, double[] ages)
    {
        var rig = new Rig();
        rig.Start();
        var queue = new VirtualMicrophoneBuffer(FloatMono, PcmMono);
        var input = Enumerable.Repeat(0.1f, 482).ToArray();
        var pcm = new byte[PacketBytes];
        ulong position = 0;
        var metrics = new VirtualMicrophoneMetrics();
        for (var i = 0; i < ages.Length; i++)
        {
            rig.Tick();
            var packet = rig.Read();
            if (i > 0 && packet.SuppliedFrames != FramesPerPacket)
                throw new InvalidOperationException($"Unexpected driver deficit at {i}.");
            if (packet.SilentFrames == 0 && packet.OldestAdmission is ulong admission)
            {
                ages[i] = (rig.Now - admission) / 10_000d;
                if (ages[i] >= 100)
                    throw new InvalidOperationException("Expired PCM published.");
            }
            if (i % 25 == 0 && !rig.Model.RefreshRoute(rig.Authority, rig.Writer))
                throw new InvalidOperationException("Route expired.");
            if (rig.Call(Query) != Ok || rig.U32(24) < FramesPerPacket)
                throw new InvalidOperationException("Missing driver credit.");
            var next = (ulong)Math.Round((i + 1) * 480d * (1 + ppm * 1e-6));
            var frames = (int)(next - position);
            queue.Add(input.AsSpan(0, frames), new(frames, 0, Clock: new(position, 48000, rig.Now)), rig.Now);
            position = next;
            var block = queue.Take(pcm, new(rig.U64(32), 48000, rig.U64(40)), (int)rig.U32(28), rig.Now);
            metrics = block.Metrics;
            if (metrics.BufferedMs is < 0 or > 100 ||
                (Math.Abs(ppm) <= 500 && i >= 4 && (!block.Primed || block.Silent || metrics.BufferedMs is < 10 or > 90)))
                throw new InvalidOperationException($"Invalid RC8C occupancy at {i}: {metrics}.");
            var oldest = rig.Now - (ulong)Math.Round(metrics.OldestMs * 10_000);
            if (rig.Send(silent: block.Silent, admission: oldest, pcm: pcm) != Ok)
                throw new InvalidOperationException($"Protocol rejected frame at {i}.");
        }
        rig.Tick();
        if (rig.Read().SuppliedFrames != FramesPerPacket || rig.Call(Query) != Ok ||
            rig.U64(48) != (ulong)ages.Length * FramesPerPacket || rig.U64(56) != rig.U64(48) ||
            rig.U64(64) != 0 || rig.U64(72) != FramesPerPacket || rig.U64(80) != 0 || rig.U64(88) != 0)
            throw new InvalidOperationException("Unexpected end-to-end frame accounting.");
        rig.Model.CloseProducer(rig.Producer, rig.Broker, rig.Writer);
        rig.Model.CloseConsumer(rig.Consumer, rig.Reader);
        queue.Clear();
        return metrics;
    }
}
