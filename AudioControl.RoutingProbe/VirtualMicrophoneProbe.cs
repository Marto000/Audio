using AudioControl.Audio;
using AudioControl.Core;

namespace AudioControl.RoutingProbe;

internal static class VirtualMicrophoneProbe
{
    private const double FirstTone = 697;
    private const double SecondTone = 1237;
    private const float Peak = 0.01f; // −40 dBFS before the 9D gain stage
    private const int PhaseMilliseconds = 1100;

    public static int Run(string[] args, Func<VirtualDriver?, VirtualPairInventory> inspect, IMicrophoneBackend microphone,
        IDuplicationBackend output, TextWriter log, TimeProvider? time = null)
    {
        if (args is not (["--inspect-virtual-microphone"] or ["--probe-virtual-microphone", "steam-4f", "--synthetic"]))
        {
            log.WriteLine("9E Status=ExplicitSyntheticSelectionRequired");
            return 2;
        }

        var stage = "Inventory";
        try
        {
            var result = Execute();
            if (args.Length == 3 && result is 0 or 1)
                log.WriteLine(result == 0 ? "9E Status=MarkerDetected" : "9E Status=MarkerAbsent");
            return result;
        }
        catch (Exception error)
        {
            // No exception messages, device IDs or paths in diagnostics.
            var (reason, code) = error switch
            {
                MicrophoneFailure failure => (failure.Error.ToString(), failure.Code),
                DuplicationFailure failure => (failure.Error.ToString(), failure.InnerException?.HResult ?? 0),
                OperationCanceledException => ("Timeout", 0),
                _ => (error.GetType().Name, error.HResult)
            };
            log.WriteLine($"9E Status=Inconclusive Stage={stage} Reason={reason} Code=0x{code:X8}");
            return 2;
        }

        int Execute()
        {
            var inventory = inspect(null);
            log.WriteLine($"9E Steam4F={inventory.Steam?.IsHistoricalPair == true} CableCandidates={inventory.CableCandidates} Live=False");
            if (args.Length == 1)
                return 0;
            if (inventory.Steam is not { IsHistoricalPair: true } pair)
            {
                log.WriteLine("9E Status=PairUnavailable");
                return 2;
            }

            stage = "Lease";
            using var microphoneLease = microphone.Acquire();
            using var outputLease = output.AcquireSession();
            stage = "Recheck";
            if (inspect(null).Steam != pair)
            {
                log.WriteLine("9E Status=PairChanged");
                return 2;
            }
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(7));
            stage = "OpenCapture";
            using var capture = microphone.Open(pair.Capture, deadline.Token);
            stage = "OpenRender";
            using var render = output.OpenRender(pair.Render);
            stage = "Format";
            var inputFormat = new DuplicationFormat(capture.Format.SampleRate, capture.Format.Channels,
                capture.Format.Bits, capture.Format.ValidBits, capture.Format.Float ? PcmEncoding.Float : PcmEncoding.Integer);
            if (!inputFormat.Supported || !render.Format.Supported ||
                capture.Capacity is <= 0 or > MicrophoneEngine.MaximumFrames ||
                render.Capacity is <= 0 or > MicrophoneEngine.MaximumFrames)
            {
                log.WriteLine("9E Status=UnsupportedFormat");
                return 2;
            }

            stage = "RecheckOpen";
            if (inspect(null).Steam != pair)
            {
                log.WriteLine("9E Status=PairChanged");
                return 2;
            }
            stage = "StartCapture";
            deadline.Token.ThrowIfCancellationRequested();
            capture.Start(deadline.Token);
            stage = "StartRender";
            deadline.Token.ThrowIfCancellationRequested();
            render.Start();
            stage = "Measure";
            var result = Measure(capture, render, inputFormat, deadline.Token, log, time ?? TimeProvider.System,
                () => inspect(pair.Driver).Steam == pair);
            stage = "Release";
            return result;
        }
    }

    private static int Measure(IMicrophoneStream capture, IDuplicationRender render, DuplicationFormat inputFormat,
        CancellationToken cancellation, TextWriter log, TimeProvider time, Func<bool> stillSelected)
    {
        var processor = new MicrophoneProcessingChain(render.Format.SampleRate, render.Format.Channels);
        processor.Configure(new() { ManualGainEnabled = true, ManualGainDb = -6, LimiterEnabled = true });
        var input = new byte[capture.Capacity * inputFormat.FrameBytes];
        var signal = new byte[render.Capacity * render.Format.FrameBytes];
        var windows = new ToneWindow[4];
        var sent = new long[windows.Length];
        var started = time.GetTimestamp();
        long renderFrame = 0;
        try
        {
            long nextCheck = 0;
            while (true)
            {
                cancellation.ThrowIfCancellationRequested();
                var elapsed = (long)time.GetElapsedTime(started).TotalMilliseconds;
                if (elapsed >= PhaseMilliseconds * windows.Length)
                    break;
                var phase = (int)(elapsed / PhaseMilliseconds);
                if (elapsed >= nextCheck)
                {
                    if (!stillSelected())
                    {
                        log.WriteLine("9E Status=PairChanged");
                        return 2;
                    }
                    render.CheckEndpoint();
                    nextCheck = elapsed + 250;
                }
                var writable = render.WritableFrames;
                if (writable < 0 || writable > render.Capacity)
                    throw new DuplicationFailure(DuplicationError.PlaybackFailed);
                if (writable > 0)
                {
                    Fill(signal, writable, render.Format, phase, renderFrame, processor);
                    cancellation.ThrowIfCancellationRequested();
                    render.Render(signal, writable);
                    renderFrame += writable;
                    sent[phase] += writable;
                }

                var packet = capture.Read(input);
                if (packet.Frames < 0 || packet.Frames > capture.Capacity ||
                    packet.Bytes != (packet.Silent ? 0 : packet.Frames * inputFormat.FrameBytes))
                    throw new MicrophoneFailure(MicrophoneError.CaptureFailed);
                if (elapsed % PhaseMilliseconds is >= 450 and < 950)
                    windows[phase].Add(input, packet, inputFormat);
                Array.Clear(input);
                if (packet.Frames <= 0)
                    Thread.Sleep(2);
            }
            render.CheckEndpoint();
            cancellation.ThrowIfCancellationRequested();
        }
        finally
        {
            Array.Clear(input);
            Array.Clear(signal);
            processor.Reset();
        }

        for (var phase = 0; phase < windows.Length; phase++)
            log.WriteLine($"Phase {phase}: {windows[phase].Frames} frames, " +
                $"697 Hz={windows[phase].First:F6}, 1237 Hz={windows[phase].Second:F6}");

        if (sent.Any(count => count < render.Format.SampleRate / 2) ||
            windows.Any(window => window.Discontinuous || window.Frames < inputFormat.SampleRate / 4))
        {
            log.WriteLine("9E Status=InsufficientContinuity");
            return 2;
        }

        bool detected = IsMarker(windows[1].First, windows[0].First, windows[2].First, windows[3].First) &&
            IsMarker(windows[2].Second, windows[0].Second, windows[1].Second, windows[3].Second);
        return detected ? 0 : 1;
    }

    internal static bool IsMarker(double expected, double baseline, double otherTone, double tail) =>
        expected >= 0.0001 && expected >= 8 * Math.Max(baseline, Math.Max(otherTone, tail));

    private static void Fill(byte[] buffer, int frames, DuplicationFormat format, int phase, long startFrame,
        MicrophoneProcessingChain processor)
    {
        var pcm = buffer.AsSpan(0, frames * format.FrameBytes);
        if (phase is 0 or 3)
        {
            pcm.Clear();
            return;
        }

        var angle = 2 * Math.PI * (phase == 1 ? FirstTone : SecondTone) / format.SampleRate;
        var stride = format.Bits / 8;
        Span<double> values = stackalloc double[format.Channels];
        for (var frame = 0; frame < frames; frame++)
        {
            values.Fill(Peak * Math.Sin(angle * (startFrame + frame)));
            processor.Process(values);
            for (var channel = 0; channel < format.Channels; channel++)
                DuplicationPcmBuffer.Encode(pcm.Slice(frame * format.FrameBytes + channel * stride, stride),
                    Math.Clamp((float)values[channel], -Peak, Peak), format);
        }
    }

    private struct ToneWindow
    {
        private double firstI, firstQ, secondI, secondQ;
        public int Frames { get; private set; }
        public bool Discontinuous { get; private set; }
        public readonly double First => Amplitude(firstI, firstQ);
        public readonly double Second => Amplitude(secondI, secondQ);

        private readonly double Amplitude(double i, double q) =>
            Frames == 0 ? 0 : 2 * Math.Sqrt(i * i + q * q) / Frames;

        public void Add(byte[] input, MicrophonePacket packet, DuplicationFormat format)
        {
            if (packet.Frames <= 0)
                return;
            Discontinuous |= packet.Discontinuity || packet.TimestampError;
            if (!packet.Silent)
            {
                var stride = format.Bits / 8;
                var firstStep = 2 * Math.PI * FirstTone / format.SampleRate;
                var secondStep = 2 * Math.PI * SecondTone / format.SampleRate;
                for (var frame = 0; frame < packet.Frames; frame++)
                {
                    var value = 0d;
                    for (var channel = 0; channel < format.Channels; channel++)
                        value += DuplicationPcmBuffer.Decode(input.AsSpan(frame * format.FrameBytes + channel * stride, stride), format);
                    value /= format.Channels;
                    var firstPhase = (Frames + frame) * firstStep;
                    var secondPhase = (Frames + frame) * secondStep;
                    firstI += value * Math.Cos(firstPhase);
                    firstQ += value * Math.Sin(firstPhase);
                    secondI += value * Math.Cos(secondPhase);
                    secondQ += value * Math.Sin(secondPhase);
                }
            }
            Frames += packet.Frames;
        }
    }
}
