using AudioControl.Audio;
using AudioControl.Core;
using NAudio.CoreAudioApi;

namespace AudioControl.Tests;

public sealed class VirtualCablePolicyTests
{
    internal static readonly CableSelection Selection = new("source", "render", "receive", "reference");
    internal static readonly CableEndpoint Source = new("source", "mic", AudioDirection.Input,
        AudioDeviceState.Active, AudioDeviceRoles.None, null, true);
    internal static readonly CableEndpoint Render = new("render", "cable", AudioDirection.Output,
        AudioDeviceState.Active, AudioDeviceRoles.None, "speaker");
    internal static readonly CableEndpoint Receiver = new("receive", "cable", AudioDirection.Input,
        AudioDeviceState.Active, AudioDeviceRoles.None, "record");
    internal static readonly CableEndpoint Sibling = Render with { Id = "line", Pin = "line", State = AudioDeviceState.Disabled };
    internal static readonly CableEndpoint Reference = Render with
        { Id = "reference", Parent = "speakers", Roles = AudioDeviceRoles.Multimedia };
    internal static readonly CableDriver Driver = new("cable", "Example", "matched", new(1, 2), "oem8.inf", "Signer", true);
    internal static readonly CableVariant Variant = new(Driver.Provider, Driver.MatchingId, Driver.Version, Driver.Signer,
        Render.Pin!, Receiver.Pin!, new Dictionary<string, AudioDirection>
        {
            ["speaker"] = AudioDirection.Output, ["record"] = AudioDirection.Input, ["line"] = AudioDirection.Output
        });
    internal static CableInventory Inventory => new(true, [Source, Render, Receiver, Sibling, Reference], [Driver]);

    [Fact]
    public void RequiresEveryPinAndDirectionDespiteIdenticalOrTranslatedNames()
    {
        Assert.Null(VirtualCablePolicy.Evaluate(Inventory, Selection));
        var renamed = Inventory with { Endpoints = Inventory.Endpoints.Select(e => e with { Name = "CABLE Input" }).ToArray() };
        Assert.NotNull(VirtualCablePolicy.Evaluate(renamed, Selection, [Variant]));
        Assert.Null(VirtualCablePolicy.Evaluate(renamed, Selection with { Render = "line" }, [Variant]));
        Assert.Null(VirtualCablePolicy.Evaluate(renamed, Selection with { Render = "renamed-id" }, [Variant]));

        CableEndpoint[][] invalid =
        [
            [Source, Render, Receiver, Reference],
            [Source, Render with { Flow = AudioDirection.Input }, Receiver, Sibling, Reference],
            [Source, Render, Receiver with { Parent = "other" }, Sibling, Reference],
            [Source, Render, Receiver, Sibling, Reference, Render with { Id = "RENDER" }],
            [Source, Render, Receiver, Sibling with { Pin = Render.Pin }, Reference],
            [Source, Render, Receiver, Sibling, Reference, Sibling with { Id = "extra", Pin = null }]
        ];
        foreach (var endpoints in invalid)
            Assert.Null(VirtualCablePolicy.Evaluate(Inventory with { Endpoints = endpoints }, Selection, [Variant]));
        Assert.Null(VirtualCablePolicy.Evaluate(Inventory with { Complete = false }, Selection, [Variant]));
    }

    [Fact]
    public void RejectsChangedDriverAndEachDefaultRoleOnAnyCablePin()
    {
        foreach (var driver in new[] { Driver with { Version = new(1, 3) }, Driver with { Signer = "Other" },
            Driver with { CatalogVerified = false }, Driver with { Inf = "unpublished.inf" }, Driver with { Provider = "Clone" } })
            Assert.Null(VirtualCablePolicy.Evaluate(Inventory with { Drivers = [driver] }, Selection, [Variant]));
        foreach (var role in new[] { AudioDeviceRoles.Console, AudioDeviceRoles.Multimedia, AudioDeviceRoles.Communications })
            foreach (var pin in new[] { Render, Receiver, Sibling })
            {
                var defaults = Inventory with { Endpoints = Inventory.Endpoints.Select(e => e == pin ? e with { Roles = role } : e).ToArray() };
                Assert.Null(VirtualCablePolicy.Evaluate(defaults, Selection, [Variant]));
            }
    }
}

public sealed class VirtualMicrophoneSafetyTests
{
    [Fact]
    public void UnverifiedCableNeverOpensWasapi()
    {
        var native = new ForbiddenNativeOutput();
        var wasapi = new WasapiVirtualMicrophoneTransport(VirtualCablePolicyTests.Selection,
            () => VirtualCablePolicyTests.Inventory, native, new EndpointEvents().Subscribe);
        var failure = Assert.Throws<VirtualMicrophoneFailure>(() => wasapi.Open(CancellationToken.None));
        Assert.Equal(VirtualMicrophoneError.UnverifiedRoute, failure.Error);
        Assert.Equal(0, native.Opens);
    }

    [Fact]
    public void WasapiAdapterUsesOnlyApprovedRenderAndFailsOnChangedTopology()
    {
        var native = new ForbiddenNativeOutput(allowRender: true);
        var inventory = VirtualCablePolicyTests.Inventory;
        var wasapi = new WasapiVirtualMicrophoneTransport(VirtualCablePolicyTests.Selection, () => inventory, native, new EndpointEvents().Subscribe,
            VerifyFixture);
        using var output = wasapi.Open(CancellationToken.None);
        Assert.Equal(VirtualCablePolicyTests.Selection.Render, native.LastRender);
        output.Start();
        output.Write(new byte[1920], 480, false, () => true);
        Assert.True(native.Render.Committed);
        output.Write(new byte[1920], 480, false, () => false);
        Assert.False(native.Render.Committed);
        inventory = inventory with { Endpoints = inventory.Endpoints.Select(e =>
            e.Id == native.LastRender ? e with { Roles = AudioDeviceRoles.Console } : e).ToArray() };
        Assert.Equal(VirtualMicrophoneError.UnverifiedRoute,
            Assert.Throws<VirtualMicrophoneFailure>(output.CheckEndpoint).Error);
        // A caller retaining the stream cannot reuse a previous successful check.
        Assert.Throws<VirtualMicrophoneFailure>(() => output.Write(new byte[1920], 480, false, () => true));
        Assert.False(native.Render.Committed);
        inventory = VirtualCablePolicyTests.Inventory;
        Assert.Throws<VirtualMicrophoneFailure>(output.CheckEndpoint);
        Assert.Equal(1, native.Opens);
    }

    [Fact]
    public void CancellationDuringWriteRejectsThePendingBlock()
    {
        using var cancel = new CancellationTokenSource();
        var native = new ForbiddenNativeOutput(allowRender: true);
        var wasapi = new WasapiVirtualMicrophoneTransport(VirtualCablePolicyTests.Selection,
            () => VirtualCablePolicyTests.Inventory, native, new EndpointEvents().Subscribe,
            VerifyFixture);
        using var output = wasapi.Open(cancel.Token);
        output.Start();
        output.Write(new byte[1920], 480, false, () =>
        {
            cancel.Cancel();
            return true;
        });
        Assert.False(native.Render.Committed);
        Assert.Throws<OperationCanceledException>(() => output.Write(new byte[1920], 480, false, () => true));
    }

    [Fact]
    public void CancellationDuringFinalVerificationPreventsNativeStart()
    {
        using var cancel = new CancellationTokenSource();
        var native = new ForbiddenNativeOutput(allowRender: true);
        var wasapi = new WasapiVirtualMicrophoneTransport(VirtualCablePolicyTests.Selection, () =>
        {
            if (native.Opens > 0)
                cancel.Cancel();
            return VirtualCablePolicyTests.Inventory;
        }, native, new EndpointEvents().Subscribe, VerifyFixture);
        using var output = wasapi.Open(cancel.Token);
        Assert.Throws<OperationCanceledException>(output.Start);
        Assert.False(native.Render.Started);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void MmDeviceEventsRevokePendingWriteWithoutWaitingForRevalidation(int notification)
    {
        var native = new ForbiddenNativeOutput(allowRender: true);
        var events = new EndpointEvents();
        var reads = 0;
        var adapter = new WasapiVirtualMicrophoneTransport(VirtualCablePolicyTests.Selection, () =>
        {
            reads++;
            return VirtualCablePolicyTests.Inventory;
        }, native, events.Subscribe, VerifyFixture);
        using var output = adapter.Open(CancellationToken.None);
        output.Start();
        var checksBeforeEvent = reads;
        output.Write(new byte[1920], 480, false, () =>
        {
            events.Raise(notification);
            return true;
        });
        Assert.False(native.Render.Committed);
        Assert.Equal(VirtualMicrophoneError.UnverifiedRoute,
            Assert.Throws<VirtualMicrophoneFailure>(() => output.WritableFrames).Error);
        Assert.Throws<VirtualMicrophoneFailure>(output.CheckEndpoint);
        Assert.Equal(checksBeforeEvent, reads);
        output.Dispose();
        output.Dispose();
        Assert.Equal(1, native.Render.Disposed);
        Assert.Equal(1, events.Disposed);
        events.Raise(notification);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EventDuringIdentityCheckOrStreamOpenRejectsAndReleasesResources(bool duringOpen)
    {
        var native = new ForbiddenNativeOutput(allowRender: true);
        var events = new EndpointEvents();
        if (duringOpen)
            native.OnOpen = () => events.Raise(1);
        var adapter = new WasapiVirtualMicrophoneTransport(VirtualCablePolicyTests.Selection, () =>
        {
            Assert.True(events.Registered);
            if (!duringOpen)
                events.Raise(0);
            return VirtualCablePolicyTests.Inventory;
        }, native, events.Subscribe, VerifyFixture);
        Assert.Throws<VirtualMicrophoneFailure>(() => adapter.Open(CancellationToken.None));
        Assert.False(native.Render.Started);
        Assert.Equal(duringOpen ? 1 : 0, native.Opens);
        Assert.Equal(native.Opens, native.Render.Disposed);
        Assert.Equal(1, events.Disposed);
    }

    [Fact]
    public void MissingSubscriptionFailsBeforeReadingInventoryOrOpeningRender()
    {
        var native = new ForbiddenNativeOutput();
        var adapter = new WasapiVirtualMicrophoneTransport(VirtualCablePolicyTests.Selection,
            () => throw new Exception("Inventario inesperado"), native, _ => throw new InvalidOperationException(), VerifyFixture);
        Assert.Equal(VirtualMicrophoneError.UnverifiedRoute,
            Assert.Throws<VirtualMicrophoneFailure>(() => adapter.Open(CancellationToken.None)).Error);
        Assert.Equal(0, native.Opens);
    }

    [Fact]
    public async Task RemovalCancelsCaptureAndLateCallbacksCannotRevokeANewAttempt()
    {
        var first = new ForbiddenNativeOutput(allowRender: true);
        var second = new ForbiddenNativeOutput(allowRender: true);
        var oldEvents = new EndpointEvents();
        var newEvents = new EndpointEvents();
        WasapiVirtualMicrophoneTransport Adapter(ForbiddenNativeOutput native, EndpointEvents events) =>
            new(VirtualCablePolicyTests.Selection, () => VirtualCablePolicyTests.Inventory, native, events.Subscribe, VerifyFixture);

        var route = new SuccessiveRoutes(Adapter(first, oldEvents), Adapter(second, newEvents));
        var engine = new MicrophoneEngine(true, new SyntheticMicrophoneBackend(() => new Reservation()),
            synthetic: new SyntheticMicrophoneBackend(() => new Reservation()), simulation: route);
        try
        {
            Assert.True(engine.StartSimulation());
            await VirtualMicrophoneSessionTests.Until(() => engine.VirtualSnapshot.State == VirtualMicrophoneState.Sending);
            oldEvents.Raise(1);
            await VirtualMicrophoneSessionTests.Until(() => engine.VirtualSnapshot.State == VirtualMicrophoneState.Error);
            Assert.Equal(VirtualMicrophoneError.UnverifiedRoute, engine.VirtualSnapshot.Error);
            Assert.Equal(1, first.Render.Disposed);
            Assert.Equal(1, oldEvents.Disposed);
            Assert.Equal(0, second.Opens);

            Assert.True(engine.StartSimulation());
            await VirtualMicrophoneSessionTests.Until(() => engine.VirtualSnapshot.State == VirtualMicrophoneState.Sending);
            var writes = Volatile.Read(ref second.Render.Writes);
            oldEvents.Raise(3);
            await VirtualMicrophoneSessionTests.Until(() => Volatile.Read(ref second.Render.Writes) > writes);
            Assert.True(engine.VirtualSnapshot.Active);
            Assert.Equal(0, newEvents.Disposed);
            newEvents.Raise(3);
            await VirtualMicrophoneSessionTests.Until(() => engine.VirtualSnapshot.State == VirtualMicrophoneState.Error);
            Assert.Equal(1, second.Render.Disposed);
            Assert.Equal(1, newEvents.Disposed);
        }
        finally { await engine.CloseAsync().WaitAsync(VirtualMicrophoneSessionTests.Timeout); }
    }

    [Fact]
    public void WindowsEndpointNotificationsRegisterAndReleasePassively()
    {
        if (Environment.GetEnvironmentVariable("AUDIOCONTROL_RC8C_MMDEVICE_PASSIVE") != "1")
            return;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var observer = new WindowsEndpointNotifications(() => { });
            observer.Dispose();
        }
    }

    [Fact]
    public void BlocksLoopbackCableSourceAndVirtualOrUnapprovedReference()
    {
        var inventory = VirtualCablePolicyTests.Inventory;
        var choice = VirtualCablePolicyTests.Selection;
        var variant = VirtualCablePolicyTests.Variant;
        Assert.Null(VirtualCablePolicy.Evaluate(inventory, choice with { Source = choice.Receiver }, [variant]));
        Assert.Null(VirtualCablePolicy.Evaluate(inventory, choice with { EchoReference = choice.Render }, [variant]));
        var unverifiedInput = VirtualCablePolicyTests.Source with { IndependentMicrophone = false };
        var changed = inventory with { Endpoints = [unverifiedInput, .. inventory.Endpoints.Skip(1)] };
        Assert.Null(VirtualCablePolicy.Evaluate(changed, choice, [variant]));
        var echoDefaultChanged = inventory with { Endpoints = inventory.Endpoints.Select(e => e.Id == choice.EchoReference
            ? e with { Roles = AudioDeviceRoles.None } : e).ToArray() };
        Assert.Null(VirtualCablePolicy.Evaluate(echoDefaultChanged, choice, [variant]));
    }

    private static VerifiedCable? VerifyFixture(CableInventory inventory, CableSelection selection) =>
        VirtualCablePolicy.Evaluate(inventory, selection, [VirtualCablePolicyTests.Variant]);

    private sealed class EndpointEvents : IDisposable
    {
        private WindowsEndpointNotifications.Notifications? callback;
        private int owner;
        public bool Registered => callback is not null;
        public int Disposed { get; private set; }

        public IDisposable Subscribe(Action invalidate)
        {
            Assert.Null(callback);
            callback = new(invalidate);
            owner = Environment.CurrentManagedThreadId;
            return this;
        }

        public void Raise(int notification)
        {
            var notifications = Assert.IsType<WindowsEndpointNotifications.Notifications>(callback);
            switch (notification)
            {
                case 0: notifications.OnDeviceAdded("sibling"); break;
                case 1: notifications.OnDeviceRemoved("render"); break;
                case 2: notifications.OnDeviceStateChanged("source", DeviceState.Disabled); break;
                case 3: notifications.OnDefaultDeviceChanged(DataFlow.Render, Role.Multimedia, null!); break;
                case 4: notifications.OnPropertyValueChanged("receiver", default); break;
                default: throw new ArgumentOutOfRangeException(nameof(notification));
            }
        }

        public void Dispose()
        {
            Assert.Equal(owner, Environment.CurrentManagedThreadId);
            Disposed++;
        }
    }

    private sealed class SuccessiveRoutes(params WasapiVirtualMicrophoneTransport[] routes) : IVirtualMicrophoneTransport
    {
        private int attempts;
        public IDisposable Reserve() => routes[attempts].Reserve();
        public IVirtualMicrophoneOutput Open(CancellationToken token) => routes[attempts++].Open(token);
    }

    private sealed class Reservation : IDisposable
    {
        public void Dispose() { }
    }

    private sealed class ForbiddenNativeOutput(bool allowRender = false) : IDuplicationBackend
    {
        public int Opens;
        public string? LastRender;
        public readonly GuardedOutput Render = new();
        public Action? OnOpen;
        public IDisposable AcquireSession() => new Reservation();
        public IDuplicationCapture OpenCapture(string endpointId) => throw new InvalidOperationException();
        public IDuplicationRender OpenRender(string endpointId)
        {
            Opens++;
            LastRender = endpointId;
            OnOpen?.Invoke();
            return allowRender ? Render : throw new InvalidOperationException();
        }
    }

    private sealed class GuardedOutput : IDuplicationRender
    {
        public bool Committed;
        public int Disposed;
        public int Writes;
        private ulong next;
        public DuplicationFormat Format => new(48000, 1, 32, 32, PcmEncoding.Float);
        public int Capacity => 480;
        public int WritableFrames => DuplicationTime.Now >= next ? Capacity : 0;
        public bool Started;
        public void Start()
        {
            Started = true;
            next = DuplicationTime.Now;
        }
        public void CheckEndpoint() { }
        public void Render(byte[] buffer, int frames) => throw new InvalidOperationException();
        public void RenderGuarded(byte[] buffer, int frames, bool silent, Func<bool> canCommit)
        {
            next += 100_000;
            Committed = !silent && canCommit();
            Interlocked.Increment(ref Writes);
        }
        public void Dispose() => Disposed++;
    }
}
