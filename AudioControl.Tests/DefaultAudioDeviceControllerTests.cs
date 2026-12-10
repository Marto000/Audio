using System.Runtime.InteropServices;
using AudioControl.Audio;
using AudioControl.Core;

namespace AudioControl.Tests;

public sealed class DefaultAudioDeviceControllerTests
{
    private const AudioDeviceRoles Main = AudioDeviceRoles.Console | AudioDeviceRoles.Multimedia;

    [Theory]
    [InlineData(AudioDirection.Output, Main, 2)]
    [InlineData(AudioDirection.Input, Main, 2)]
    [InlineData(AudioDirection.Output, AudioDeviceRoles.Communications, 1)]
    [InlineData(AudioDirection.Input, AudioDeviceRoles.Communications, 1)]
    [InlineData(AudioDirection.Output, AudioDeviceRoles.Console, 1)]
    [InlineData(AudioDirection.Input, AudioDeviceRoles.Multimedia, 1)]
    public async Task SwitchesRequestedRolesAndVerifiesWithoutTouchingVolumeOrMute(
        AudioDirection direction, AudioDeviceRoles roles, int count)
    {
        var native = new FakeSession();
        var target = direction == AudioDirection.Output ? native.Output : native.Input;
        var controller = Create(native);

        var result = await controller.SetDefaultAsync(target.Id, direction, roles, default);

        Assert.Equal(count, result.Roles.Count);
        Assert.All(result.Roles, role =>
        {
            Assert.True(role.Succeeded);
            Assert.Equal(target.Id, role.EffectiveId);
            Assert.True(roles.HasFlag(role.Role));
        });
        Assert.Equal(count, native.Writes.Count);
        Assert.Equal(target, native.Devices[target.Id]);
        Assert.Equal(1, native.Disposals);
    }

    [Fact]
    public async Task ProbeReleasesSessionWithoutWriting()
    {
        var native = new FakeSession();
        Assert.Equal(DefaultDeviceSupport.Available, await Create(native).ProbeAsync(default));
        Assert.Empty(native.Writes);
        Assert.Equal(1, native.Disposals);
    }

    [Fact]
    public async Task MissingComClassDisablesCapabilityAndNeverWrites()
    {
        var log = new List<string>();
        var controller = new DefaultAudioDeviceController(
            () => throw new COMException("class not registered", unchecked((int)0x80040154)),
            (operation, _) => log.Add(operation));

        Assert.Equal(DefaultDeviceSupport.Unsupported, await controller.ProbeAsync(default));
        var result = await controller.SetDefaultAsync("target", AudioDirection.Output, Main, default);

        Assert.Equal(DefaultDeviceSupport.Unsupported, result.Support);
        Assert.Equal(2, result.Roles.Count);
        Assert.All(result.Roles, role => Assert.Equal(DefaultRoleStatus.Unsupported, role.Status));
        Assert.Equal(2, log.Count);
    }

    [Theory]
    [InlineData(unchecked((int)0x80004001), DefaultRoleStatus.Unsupported)]
    [InlineData(unchecked((int)0x80070005), DefaultRoleStatus.AccessDenied)]
    [InlineData(unchecked((int)0x80004005), DefaultRoleStatus.Failed)]
    public async Task ReportsPartialResultsAndKeepsPreviouslyAppliedRole(int hr, DefaultRoleStatus status)
    {
        var native = new FakeSession { BeforeWrite = (_, role) =>
        {
            if (role == AudioDeviceRoles.Multimedia)
                throw new COMException("write failed", hr);
        }};
        var result = await Create(native).SetDefaultAsync(native.Output.Id, AudioDirection.Output, Main, default);

        Assert.Collection(result.Roles,
            role => Assert.True(role.Succeeded),
            role =>
            {
                Assert.Equal(status, role.Status);
                Assert.True(role.Verified);
                Assert.Equal("old", role.EffectiveId);
            });
        Assert.Equal(2, native.Writes.Count);
        Assert.Equal(1, native.Disposals);
    }

    [Fact]
    public async Task DoesNotWriteADeviceDisconnectedAfterFirstRole()
    {
        var native = new FakeSession();
        native.BeforeWrite = (id, _) => native.Devices[id] = native.Output with { State = AudioDeviceState.Disconnected };

        var result = await Create(native).SetDefaultAsync(native.Output.Id, AudioDirection.Output, Main, default);

        Assert.Single(native.Writes);
        Assert.Equal(DefaultRoleStatus.Unavailable, result.Roles[1].Status);
        Assert.Equal("old", result.Roles[1].EffectiveId);
    }

    [Fact]
    public async Task IncompatibleDirectionNeverReachesPolicy()
    {
        var native = new FakeSession();
        var result = await Create(native).SetDefaultAsync(native.Input.Id, AudioDirection.Output, Main, default);

        Assert.Empty(native.Writes);
        Assert.All(result.Roles, role => Assert.Equal(DefaultRoleStatus.Unsupported, role.Status));
    }

    [Fact]
    public async Task VerificationAfterAllWritesDetectsExternalChangeToEarlierRole()
    {
        var native = new FakeSession();
        native.BeforeWrite = (_, role) =>
        {
            if (role == AudioDeviceRoles.Multimedia)
                native.Defaults[(AudioDirection.Output, AudioDeviceRoles.Console)] = "external";
        };

        var result = await Create(native).SetDefaultAsync(native.Output.Id, AudioDirection.Output, Main, default);

        Assert.Equal(DefaultRoleStatus.Unverified, result.Roles[0].Status);
        Assert.Equal("external", result.Roles[0].EffectiveId);
        Assert.True(result.Roles[1].Succeeded);
        Assert.Equal(2, native.Writes.Count);
    }

    [Fact]
    public async Task FailedVerificationNeverReportsSuccess()
    {
        var native = new FakeSession();
        native.AfterWrite = () => native.FailReads = true;

        var result = await Create(native).SetDefaultAsync(native.Output.Id, AudioDirection.Output, AudioDeviceRoles.Console, default);
        var role = Assert.Single(result.Roles);
        Assert.False(role.Verified);
        Assert.False(role.Succeeded);
        Assert.Equal(DefaultRoleStatus.Unverified, role.Status);
    }

    [Fact]
    public async Task RoleAlreadyEffectiveIsVerifiedWithoutRedundantWrite()
    {
        var native = new FakeSession();
        native.Defaults[(AudioDirection.Input, AudioDeviceRoles.Console)] = native.Input.Id;

        var result = await Create(native).SetDefaultAsync(native.Input.Id, AudioDirection.Input, Main, default);

        Assert.Equal(DefaultRoleStatus.AlreadyDefault, result.Roles[0].Status);
        Assert.True(result.Roles[0].Succeeded);
        Assert.Single(native.Writes);
    }

    [Fact]
    public async Task ConcurrentOperationsKeepRoleGroupsTogether()
    {
        var native = new FakeSession();
        using var release = new ManualResetEventSlim();
        var firstWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        native.BeforeWrite = (id, role) =>
        {
            if (id == native.Output.Id && role == AudioDeviceRoles.Console)
            {
                firstWrite.TrySetResult();
                Assert.True(release.Wait(TimeSpan.FromSeconds(5)));
            }
        };
        var controller = Create(native);
        var first = controller.SetDefaultAsync(native.Output.Id, AudioDirection.Output, Main, default);
        Task<DefaultDeviceChangeResult> second;
        try
        {
            await firstWrite.Task.WaitAsync(TimeSpan.FromSeconds(5));
            second = controller.SetDefaultAsync(native.Input.Id, AudioDirection.Input, Main, default);
        }
        finally { release.Set(); }

        await Task.WhenAll(first, second);
        Assert.Equal(new[] { "out", "out", "in", "in" }, native.Writes.Select(write => write.Id));
        Assert.Equal(2, native.Disposals);
    }

    private static DefaultAudioDeviceController Create(FakeSession session) => new(() => session, (_, _) => { });

    private sealed class FakeSession : IDefaultDeviceSession
    {
        public AudioDevice Output { get; } = new("out", "Output", AudioDirection.Output, AudioDeviceState.Active, AudioDeviceRoles.None, 71, true);
        public AudioDevice Input { get; } = new("in", "Input", AudioDirection.Input, AudioDeviceState.Active, AudioDeviceRoles.None, 35, false);
        public Dictionary<string, AudioDevice> Devices { get; }
        public Dictionary<(AudioDirection, AudioDeviceRoles), string> Defaults { get; } = [];
        public List<(string Id, AudioDeviceRoles Role)> Writes { get; } = [];
        public Action<string, AudioDeviceRoles>? BeforeWrite { get; set; }
        public Action? AfterWrite { get; set; }
        public bool FailReads { get; set; }
        public int Disposals { get; private set; }

        public FakeSession() => Devices = new() { [Output.Id] = Output, [Input.Id] = Input };

        public bool IsActive(string id, AudioDirection direction)
        {
            if (!Devices.TryGetValue(id, out var device) || device.State != AudioDeviceState.Active)
                return false;
            if (direction != device.Direction)
                throw new NotSupportedException();

            return true;
        }

        public string ReadDefault(AudioDirection direction, AudioDeviceRoles role) =>
            FailReads ? throw new COMException("could not verify") : Defaults.GetValueOrDefault((direction, role), "old");

        public void SetDefault(string id, AudioDeviceRoles role)
        {
            Writes.Add((id, role));
            BeforeWrite?.Invoke(id, role);
            Defaults[(Devices[id].Direction, role)] = id;
            AfterWrite?.Invoke();
        }

        public void Dispose() => Disposals++;
    }
}
