using AudioControl.App;
using AudioControl.Audio;
using AudioControl.Core;

namespace AudioControl.Tests;

public sealed partial class AudioEndpointViewModelTests
{
    [Fact]
    public void Rc5MissingInactiveLabelDoesNotInvalidateRoutingInventory()
    {
        foreach (var state in Enum.GetValues<AudioDeviceState>())
            Assert.Equal(state is AudioDeviceState.Active or AudioDeviceState.Unknown,
                CoreAudioDeviceSource.NameFailure(state).HasFlag(AudioReadIssues.PartialData));
    }

    [Fact]
    public Task Rc5FavoritesAliasesAndEarGuardFollowPreferences() => OnDispatcher(async dispatcher =>
    {
        var monitor = new FakeMonitor();
        var store = new FakePreferences();
        var shell = new ShellViewModel(store, _ => { }, monitor, new FakeControl(),
            new FakeDefaults(), new FakeSessionMonitor(), Rethrow, dispatcher);
        shell.AudioDevices.Start();
        try
        {
            Assert.False(shell.EarGuard);
            shell.EarGuard = true;
            Assert.True(store.Current.EarGuard);
            Assert.NotEmpty(shell.EarGuardNotice);
            var ready = WaitForFeaturedAsync(shell.AudioDevices);
            monitor.Publish(Output);
            var row = await ready;
            Assert.Empty(shell.AudioDevices.Favorites);
            var editor = shell.Personalization.Device(Output.Id);
            editor.Alias = "Desk";
            editor.Favorite = true;
            Assert.Same(row, Assert.Single(shell.AudioDevices.Favorites));
            Assert.Equal("Desk", row.Name);
            Assert.Equal($"Desk ({Output.Name})", Assert.Single(shell.Duplication.Endpoints).Name);
            editor.Hidden = true;
            Assert.Empty(shell.AudioDevices.Favorites);
        }
        finally
        {
            await Task.WhenAll(shell.AudioDevices.StopAsync(), shell.Mixer.StopAsync(),
                shell.Profiles.CloseAsync(), shell.Microphone.CloseAsync(), shell.Duplication.CloseAsync());
        }
    });

    [Fact]
    public Task Rc5MicGroupsRequireObservedSignalAndFilterUnpluggedInputs() => OnDispatcher(async dispatcher =>
    {
        var capture = new SignalCapture();
        var vm = new MicrophoneViewModel(capture, k => k, dispatcher);
        var view = new MicrophoneView { DataContext = vm };
        var mic = Output with { Direction = AudioDirection.Input };
        vm.SetEndpoints(new([mic, mic with { Id = "off", State = AudioDeviceState.Disabled },
            mic with { Id = "gone", State = AudioDeviceState.Disconnected }]));
        await dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        Assert.Equal(2, view.EndpointSelector.Items.Groups?.Count);
        Assert.Equal("MicInactive", vm.Endpoints[1].Category);
        vm.Selected = vm.Endpoints[0];
        Assert.Equal("MicActive", vm.Selected.Category);
        capture.Snapshot = new(MicrophoneState.Capturing, Peak: 0.1);
        vm.Refresh();
        Assert.Equal("MicSignal", vm.Selected?.Category);
        vm.Developer = true;
        Assert.Equal(3, vm.Endpoints.Count);
        await vm.CloseAsync();
    });

    private sealed class SignalCapture : IMicrophoneCapture
    {
        public bool Enabled => true;
        public MicrophoneSnapshot Snapshot { get; set; }
        public bool Start(string? endpointId) => throw new InvalidOperationException();
        public void Stop() { }
        public void SetSuspended(bool suspended) { }
        public Task CloseAsync() => Task.CompletedTask;
    }
}
