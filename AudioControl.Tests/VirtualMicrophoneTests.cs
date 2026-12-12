using System.IO;
using AudioControl.Audio;
using AudioControl.Core;
using AudioControl.RoutingProbe;
using NAudio.CoreAudioApi;

namespace AudioControl.Tests;

public sealed class VirtualMicrophoneTests
{
    private static readonly VirtualEndpoint Render = new(VirtualPair.SteamRender, DataFlow.Render, VirtualPair.SteamParent, false);
    private static readonly VirtualEndpoint Capture = new(VirtualPair.SteamCapture, DataFlow.Capture, VirtualPair.SteamParent, false);
    private static readonly VirtualDriver Driver = new(VirtualPair.SteamParent, "Valve Corporation", "8.33.15.17",
        "SteamStreamingMicrophone", true, "Microsoft Windows Hardware Compatibility Publisher");
    private static readonly VirtualPairInventory Verified = VirtualPairInventory.Evaluate([Render, Capture], [Driver]);
    private static readonly string[] Synthetic = ["--probe-virtual-microphone", "steam-4f", "--synthetic"];

    [Fact]
    public void RequiresUniqueActiveDirectionsSeparateFromEveryDefaultRole()
    {
        Assert.NotNull(Verified.Steam);
        VirtualEndpoint[][] unsafeGroups =
        [
            [], [Render], [Capture], [Render, Capture with { Parent = "Other" }],
            [Render, Capture with { Flow = DataFlow.Render }], [Render with { Default = true }, Capture],
            [Render, Capture with { Default = true }], [Render, Capture, Capture with { Id = "extra" }],
            [Render with { Id = "Steam Streaming Microphone" }, Capture],
            [Render with { Id = Capture.Id }, Capture with { Id = Render.Id }]
        ];
        foreach (var group in unsafeGroups)
            Assert.Null(VirtualPairInventory.Evaluate(group, [Driver]).Steam);
        Assert.Throws<InvalidOperationException>(() =>
            VirtualPairInventory.Evaluate([Render, Capture, Capture with { Parent = "Other" }], [Driver]));
    }

    [Fact]
    public void MissingUnsignedAmbiguousOrChangedDriverCannotAuthorizeTest()
    {
        VirtualDriver[][] cases =
        [
            [], [Driver, Driver], [Driver with { Signed = false }], [Driver with { Signer = "Other" }],
            [Driver with { Version = "8.33.15.18" }], [Driver with { Provider = "Valve" }],
            [Driver with { Parent = "Other" }]
        ];
        foreach (var drivers in cases)
            Assert.Null(VirtualPairInventory.Evaluate([Render, Capture], drivers).Steam);
    }

    [Fact]
    public void ExternalCableIsInventoryOnlyEvenWhenSigned()
    {
        const string parent = @"ROOT\MEDIA\0001";
        var driver = Driver with { Parent = parent, Provider = "VB-Audio Software", MatchingId = "VBAudioVACWDM" };
        VirtualEndpoint[] endpoints = [Render with { Parent = parent }, Capture with { Parent = parent }];
        var inventory = VirtualPairInventory.Evaluate(endpoints, [driver]);
        Assert.Equal(1, inventory.CableCandidates);
        Assert.Null(inventory.Steam);
        Assert.Equal(0, VirtualPairInventory.Evaluate(endpoints, [driver with { MatchingId = "VBAudioVACWDM2" }]).CableCandidates);
        Assert.Equal(0, VirtualPairInventory.Evaluate(endpoints, [driver with { Signed = false }]).CableCandidates);
        var rig = new Rig();
        Assert.Equal(2, rig.Run(() => inventory));
        Assert.Empty(rig.Events);
    }

    [Theory]
    [InlineData("oem31.inf", true)]
    [InlineData("OEM0.INF", true)]
    [InlineData("oem.inf", false)]
    [InlineData(@"..\oem0.inf", false)]
    [InlineData(@"oem\1.inf", false)]
    [InlineData("oem1.inf:alt", false)]
    public void OnlyPublishedInfNamesCanReachCatalogVerification(string name, bool expected) =>
        Assert.Equal(expected, VirtualPairInventory.IsPublishedInf(name));

    [Fact]
    public void PassiveInspectionAndInvalidSelectionsNeverLeaseOrOpenAudio()
    {
        var rig = new Rig();
        Assert.Equal(0, rig.Run(() => Verified, ["--inspect-virtual-microphone"]));
        Assert.Contains("Live=False", rig.Log.ToString());
        Assert.DoesNotContain("Marker", rig.Log.ToString());
        string[][] invalid = [[], [Synthetic[0]], [Synthetic[0], Synthetic[1]], [Synthetic[0], "other", Synthetic[2]],
            [.. Synthetic, "--force"]];
        foreach (var args in invalid)
            Assert.Equal(2, rig.Run(() => throw new Xunit.Sdk.XunitException("Unexpected inventory"), args));
        Assert.DoesNotContain("Unexpected", rig.Log.ToString());
        Assert.DoesNotContain("Inconclusive", rig.Log.ToString());
        Assert.Empty(rig.Events);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void TopologyChangeReleasesEverythingBeforeStart(int change)
    {
        var rig = new Rig();
        var count = 0;
        Assert.Equal(2, rig.Run(() => ++count < change ? Verified : new(null, 0)));
        Assert.Contains("PairChanged", rig.Log.ToString());
        Assert.DoesNotContain("start", rig.Events);
        Assert.Equal(change == 2 ? "mic,out,-out,-mic" : "mic,out,input,output,-output,-input,-out,-mic",
            string.Join(',', rig.Events));
    }

    [Fact]
    public void RoleChangeDuringMarkerAbortsWithoutAutomaticRestart()
    {
        var rig = new Rig();
        var count = 0;
        Assert.Equal(2, rig.Run(() => ++count < 11 ? Verified : new(null, 0)));
        Assert.Contains("PairChanged", rig.Log.ToString());
        Assert.DoesNotContain("MarkerDetected", rig.Log.ToString());
        Assert.True(rig.BuffersCleared);
        Assert.Equal("mic,out,input,output,start,start,-output,-input,-out,-mic", string.Join(',', rig.Events));
    }

    [Fact]
    public void NativeFailureReportsStageAndCodeWithoutIdentityOrFallback()
    {
        var rig = new Rig { Denied = true };
        Assert.Equal(2, rig.Run(() => Verified));
        Assert.Contains("Stage=OpenCapture Reason=AccessDenied Code=0x80070005", rig.Log.ToString());
        Assert.DoesNotContain(Capture.Id, rig.Log.ToString());
        Assert.Equal("mic,out,-out,-mic", string.Join(',', rig.Events));
    }

    [Theory]
    [InlineData("loop", 0, "MarkerDetected")]
    [InlineData("silence", 1, "MarkerAbsent")]
    [InlineData("gap", 2, "InsufficientContinuity")]
    [InlineData("no-write", 2, "InsufficientContinuity")]
    [InlineData("corrupt", 2, "CaptureFailed")]
    [InlineData("lost", 2, "DestinationDisconnected")]
    [InlineData("release", 2, "Stage=Release")]
    [InlineData("format", 2, "UnsupportedFormat")]
    public void SyntheticRoundTripUsesProcessedSignalAndClearsBuffers(string mode, int code, string status)
    {
        var rig = new Rig { Mode = mode };
        Assert.Equal(code, rig.Run(() => Verified));
        Assert.Contains(status, rig.Log.ToString());
        Assert.EndsWith("-output,-input,-out,-mic", string.Join(',', rig.Events));
        Assert.True(rig.BuffersCleared);
        if (code != 0)
            Assert.DoesNotContain("MarkerDetected", rig.Log.ToString());
        if (mode == "loop")
            Assert.InRange(rig.Peak, 0.0049f, 0.0052f); // -6 dB gain applied to a 0.01 peak
    }

    [Fact]
    public void PersistentToneOrTooWeakAMarkerDoesNotCount()
    {
        Assert.False(VirtualMicrophoneProbe.IsMarker(0.001, 0, 0, 0.001));
        Assert.False(VirtualMicrophoneProbe.IsMarker(0.00009, 0, 0, 0));
        Assert.False(VirtualMicrophoneProbe.IsMarker(0.001, 0, 0.0002, 0));
    }

    // The test clock advances by one 10 ms block per read. No physical endpoint or delay.
    private sealed class Rig : TimeProvider, IMicrophoneBackend, IDuplicationBackend, IMicrophoneStream, IDuplicationRender
    {
        private long ticks;
        private byte[]? rendered, captured;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => ticks;
        public string Mode { get; init; } = "loop";
        public bool Denied { get; init; }
        public List<string> Events { get; } = [];
        public StringWriter Log { get; } = new();
        public bool BuffersCleared => (rendered?.All(b => b == 0) ?? true) && (captured?.All(b => b == 0) ?? true);
        public float Peak { get; private set; }

        public int Run(Func<VirtualPairInventory> inspect, string[]? args = null) =>
            VirtualMicrophoneProbe.Run(args ?? Synthetic, _ => inspect(), this, this, Log, this);

        public IDisposable Acquire() => new Lease(Events, "mic");
        public IDisposable AcquireSession() => new Lease(Events, "out");
        public IMicrophoneStream Open(string id, CancellationToken token)
        {
            if (id != Capture.Id) throw new InvalidOperationException();
            if (Denied) throw new MicrophoneFailure(MicrophoneError.AccessDenied, unchecked((int)0x80070005));
            Events.Add("input");
            return this;
        }

        public IDuplicationCapture OpenCapture(string id) => throw new NotSupportedException();
        public IDuplicationRender OpenRender(string id)
        {
            if (id != VirtualPair.SteamRender) throw new InvalidOperationException();
            Events.Add("output");
            return this;
        }

        MicrophoneFormat IMicrophoneStream.Format => new(48000, 1, 32, 32, true);
        public DuplicationFormat Format => new(48000, Mode == "format" ? 6 : 1, 32, 32, PcmEncoding.Float);
        public int Capacity => 480;
        public int WritableFrames => Mode == "no-write" ? 0 : Capacity;
        public void Start(CancellationToken token) => Events.Add("start");
        public void Start() => Events.Add("start");
        public void Wait(CancellationToken token) => throw new NotSupportedException();
        public void CheckEndpoint()
        {
            if (Mode == "lost" && ticks >= 1500)
                throw new DuplicationFailure(DuplicationError.DestinationDisconnected);
        }

        public void Render(byte[] buffer, int frames)
        {
            rendered = buffer;
            if (ticks >= 1600)
                for (var i = 0; i < frames; i++)
                    Peak = Math.Max(Peak, Math.Abs(BitConverter.ToSingle(buffer, i * 4)));
        }

        public MicrophonePacket Read(byte[] buffer)
        {
            ticks += 10;
            captured = buffer;
            if (Mode == "silence" || rendered is null)
                return new(Capacity, 0, Silent: true);
            rendered.CopyTo(buffer, 0);
            return new(Capacity, Mode == "corrupt" ? 1 : buffer.Length, Discontinuity: Mode == "gap" && ticks == 1700);
        }

        public void Dispose()
        {
            var first = !Events.Contains("-output");
            Events.Add(first ? "-output" : "-input");
            if (first && Mode == "release")
                throw new MicrophoneFailure(MicrophoneError.ReleaseFailed);
        }

        private sealed class Lease : IDisposable
        {
            private readonly Action release;
            public Lease(List<string> events, string name)
            {
                events.Add(name);
                release = () => events.Add("-" + name);
            }
            public void Dispose() => release();
        }
    }
}
