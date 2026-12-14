using System.Runtime.InteropServices;
using AudioControl.Audio;
using AudioControl.Core;
using NAudio.CoreAudioApi.Interfaces;
using IAudioSessionControl2 = AudioControl.Audio.AudioSessionInterop.IAudioSessionControl2;
using IAudioSessionEvents = AudioControl.Audio.AudioSessionInterop.IAudioSessionEvents;
using ISimpleAudioVolume = AudioControl.Audio.AudioSessionInterop.ISimpleAudioVolume;

namespace AudioControl.Tests;

public sealed class SessionWatchTests
{
    [Fact]
    public void EarGuardOnlyConsumesFreshApplicationTicketsOnce()
    {
        var policy = new SessionStartPolicy();
        var native = new SimulatedControl();
        using var watch = new SessionWatch(native, "instance", new SimulatedProcess(),
            () => true, () => { }, Unexpected, _ => { });
        var session = watch.Read(new("output", "instance:instance"), "Speakers");
        Assert.Null(policy.Current);
        policy.Configure(true, new(false, 100));
        Assert.False(watch.ApplyStartLevel(policy, session));
        watch.InitialSetting = policy.Current;
        policy.Configure(false, new(false, 100));
        policy.Configure(true, new(false, 100));
        Assert.False(watch.ApplyStartLevel(policy, session));
        watch.InitialSetting = policy.Current;
        Assert.False(watch.ApplyStartLevel(policy, session with { IsSystemSound = true }));
        Assert.Empty(native.VolumeWrites);
        watch.InitialSetting = policy.Current;
        Assert.True(watch.ApplyStartLevel(policy, session));
        watch.SetVolume(0.65f);
        Assert.False(watch.ApplyStartLevel(policy, session));
        Assert.Equal(new[] { 0.2f, 0.65f }, native.VolumeWrites);
        policy.Configure(true, new(false, 12));
        Assert.Equal(12, policy.Current?.Percent);
        policy.Configure(true, new(true, 100));
        Assert.Null(policy.Current);
    }

    [Fact]
    public void OwnContextIsReconciledAndExternalCallbackDuringSetterStillMarksSessionDirty()
    {
        var native = new SimulatedControl();
        var notifications = 0;
        var endpointActive = true;
        var process = new SimulatedProcess();
        using var watch = new SessionWatch(native, "instance", process, () => endpointActive,
            () => notifications++, Unexpected, _ => { });
        var key = new AudioSessionKey("output", "instance:instance");
        Assert.False(watch.Read(key, "Speakers").IsMuted);

        native.AfterOwnNotification = () => Assert.Equal(0, notifications);
        watch.SetMute(true);
        Assert.Equal(1, notifications);
        Assert.True(watch.Read(key, "Speakers").IsMuted);

        native.AfterOwnNotification = () =>
        {
            Assert.Equal(1, notifications);
            native.ExternalChange(0.52f, true);
            Assert.Equal(2, notifications);
        };
        watch.SetMute(false);
        var effective = watch.Read(key, "Speakers");
        Assert.True(effective.IsMuted);
        Assert.Equal(52, effective.VolumePercent);
        Assert.Equal(new[] { true, false }, native.MuteWrites);
        Assert.NotEqual(Guid.Empty, native.Context);
        endpointActive = false;
        Assert.Throws<COMException>(() => watch.SetVolume(0.61f));
        Assert.Empty(native.VolumeWrites);
    }

    [Fact]
    public void RepeatedExpiryAndReopenReleaseNotificationProcessHandleAndControl()
    {
        var key = new AudioSessionKey("output", "instance:instance");
        var observations = new HashSet<AudioSessionTarget>();
        for (var index = 0; index < 12; index++)
        {
            var native = new SimulatedControl();
            var process = new SimulatedProcess();
            var releases = 0;
            using (var watch = new SessionWatch(native, "instance", process, () => true, () => { },
                Unexpected, control =>
                {
                    Assert.Same(native, control);
                    Assert.Null(native.Events);
                    Assert.True(process.Disposed);
                    releases++;
                }))
            {
                var value = watch.Read(key, "Speakers");
                Assert.True(value.ControlTarget.HasValue);
                Assert.True(observations.Add(value.ControlTarget.Value));
                native.Events!.OnStateChanged(AudioSessionState.AudioSessionStateExpired);
                Assert.False(watch.IsAvailable());
                Assert.Null(watch.Read(key, "Speakers").ControlTarget);
                Assert.Throws<COMException>(() => watch.SetMute(true));
                Assert.Empty(native.MuteWrites);
            }
            Assert.Equal(1, releases);
            Assert.Null(native.Events);
        }
    }

    private static void Unexpected(string _, Exception error) => throw new InvalidOperationException("Unexpected fake failure", error);

    private sealed class SimulatedProcess : IAudioProcessResolver, IAudioProcessObservation
    {
        public AudioApplicationIdentity Identity { get; } = new("test", "Test", default);
        public bool HasExited => Disposed;
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
        public IAudioProcessObservation Observe(uint processId, Action exited) => this;
    }

    private sealed class SimulatedControl : IAudioSessionControl2, ISimpleAudioVolume
    {
        private float scalar = 0.25f;
        private bool muted;
        public IAudioSessionEvents? Events { get; private set; }
        public List<bool> MuteWrites { get; } = [];
        public List<float> VolumeWrites { get; } = [];
        public Guid Context { get; private set; }
        public Action? AfterOwnNotification { get; set; }

        public int SetMasterVolume(float volume, in Guid context)
        {
            scalar = volume;
            VolumeWrites.Add(volume);
            Notify(context);
            return 0;
        }

        public int SetMute(bool value, in Guid context)
        {
            muted = value;
            MuteWrites.Add(value);
            Context = context;
            Notify(context);
            AfterOwnNotification?.Invoke();
            return 0;
        }

        public void ExternalChange(float volume, bool value)
        {
            scalar = volume;
            muted = value;
            Notify(Guid.NewGuid());
        }

        private void Notify(Guid context)
        {
            var pointer = Marshal.AllocHGlobal(Marshal.SizeOf<Guid>());
            try
            {
                Marshal.StructureToPtr(context, pointer, false);
                Events?.OnSimpleVolumeChanged(scalar, muted, pointer);
            }
            finally { Marshal.FreeHGlobal(pointer); }
        }

        public int GetMasterVolume(out float value) { value = scalar; return 0; }
        public int GetMute(out bool value) { value = muted; return 0; }
        public int GetState(out AudioSessionState state) { state = AudioSessionState.AudioSessionStateActive; return 0; }
        public int GetDisplayName(out nint name) { name = 0; return 0; }
        public int GetSessionIdentifier(out nint id) { id = 0; return 0; }
        public int GetSessionInstanceIdentifier(out nint id) { id = 0; return 0; }
        public int GetProcessId(out uint id) { id = 8; return 0; }
        public int IsSystemSoundsSession() => 1;
        public int RegisterAudioSessionNotification(IAudioSessionEvents callback) { Events = callback; return 0; }
        public int UnregisterAudioSessionNotification(IAudioSessionEvents callback)
        {
            Assert.Same(Events, callback);
            Events = null;
            return 0;
        }

        public void ReservedSetDisplayName() => throw new NotSupportedException();
        public void ReservedGetIconPath() => throw new NotSupportedException();
        public void ReservedSetIconPath() => throw new NotSupportedException();
        public void ReservedGetGroupingParam() => throw new NotSupportedException();
        public void ReservedSetGroupingParam() => throw new NotSupportedException();
    }
}
