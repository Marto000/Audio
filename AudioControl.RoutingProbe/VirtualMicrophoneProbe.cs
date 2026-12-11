using System.Diagnostics;
using AudioControl.Audio;
using AudioControl.Core;

namespace AudioControl.RoutingProbe;

internal static class VirtualMicrophoneProbe
{
    // Only the two children of the Valve PnP instance verified on this machine.
    private const string RenderId = "{0.0.0.00000000}.{8bc5389c-32d1-4487-ab1e-f136d6b5dbb9}";
    private const string CaptureId = "{0.0.1.00000000}.{47afa5d3-6bfd-496b-9b5b-d7bdea27acc6}";
    private const double FirstTone = 697;
    private const double SecondTone = 1237;
    private const float Peak = 0.01f; // −40 dBFS
    private const int PhaseMilliseconds = 1100;

    public static int Run()
    {
        try
        {
            return Measure();
        }
        catch (Exception error) when (error is MicrophoneFailure or DuplicationFailure or
            OperationCanceledException or System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            Console.Error.WriteLine($"4F inconclusive: {error.GetType().Name} ({error.Message})");
            return 2;
        }
    }

    private static int Measure()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(7));
        var cancellation = deadline.Token;
        var microphone = new WindowsMicrophoneBackend();
        var output = new WindowsDuplicationBackend();
        using var microphoneLease = microphone.Acquire();
        using var outputLease = output.AcquireSession();
        using var capture = microphone.Open(CaptureId, cancellation);
        using var render = output.OpenRender(RenderId);
        if (render.Capacity is <= 0 or > MicrophoneEngine.MaximumFrames)
            return 2;

        var inputFormat = new DuplicationFormat(capture.Format.SampleRate, capture.Format.Channels,
            capture.Format.Bits, capture.Format.ValidBits, capture.Format.Float ? PcmEncoding.Float : PcmEncoding.Integer);
        var input = new byte[capture.Capacity * inputFormat.FrameBytes];
        var signal = new byte[render.Capacity * render.Format.FrameBytes];
        var windows = new ToneWindow[4];
        var clock = new Stopwatch();
        long renderFrame = 0;
        try
        {
            capture.Start(cancellation);
            render.Start();
            clock.Start();
            while (clock.ElapsedMilliseconds < PhaseMilliseconds * windows.Length)
            {
                cancellation.ThrowIfCancellationRequested();
                var elapsed = (int)clock.ElapsedMilliseconds;
                var phase = Math.Min(elapsed / PhaseMilliseconds, windows.Length - 1);
                var writable = render.WritableFrames;
                if (writable > 0)
                {
                    Fill(signal, writable, render.Format, phase, renderFrame);
                    render.Render(signal, writable);
                    renderFrame += writable;
                }

                var packet = capture.Read(input);
                if (elapsed % PhaseMilliseconds is >= 450 and < 950)
                    windows[phase].Add(input, packet, inputFormat);
                Array.Clear(input);
                if (packet.Frames <= 0)
                    Thread.Sleep(2);
            }
            render.CheckEndpoint();
        }
        finally
        {
            Array.Clear(input);
            Array.Clear(signal);
        }

        for (var phase = 0; phase < windows.Length; phase++)
            Console.WriteLine($"Phase {phase}: {windows[phase].Frames} frames, " +
                $"697 Hz={windows[phase].First:F6}, 1237 Hz={windows[phase].Second:F6}");

        if (windows.Any(window => window.Discontinuous || window.Frames < inputFormat.SampleRate / 4))
        {
            Console.WriteLine("4F inconclusive: insufficient continuous capture.");
            return 2;
        }

        bool detected = IsMarker(windows[1].First, windows[0].First, windows[2].First, windows[3].First) &&
            IsMarker(windows[2].Second, windows[0].Second, windows[1].Second, windows[3].Second);
        Console.WriteLine(detected ? "4F marker detected." : "4F marker not detected.");
        return detected ? 0 : 1;
    }

    private static bool IsMarker(double expected, double baseline, double otherTone, double tail) =>
        expected >= 0.0001 && expected >= 8 * Math.Max(baseline, Math.Max(otherTone, tail));

    private static void Fill(byte[] buffer, int frames, DuplicationFormat format, int phase, long startFrame)
    {
        var pcm = buffer.AsSpan(0, frames * format.FrameBytes);
        if (phase is 0 or 3)
        {
            pcm.Clear();
            return;
        }

        var angle = 2 * Math.PI * (phase == 1 ? FirstTone : SecondTone) / format.SampleRate;
        var stride = format.Bits / 8;
        for (var frame = 0; frame < frames; frame++)
        {
            var sample = Peak * (float)Math.Sin(angle * (startFrame + frame));
            for (var channel = 0; channel < format.Channels; channel++)
                DuplicationPcmBuffer.Encode(pcm.Slice(frame * format.FrameBytes + channel * stride, stride), sample, format);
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
            Discontinuous |= packet.Discontinuity;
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