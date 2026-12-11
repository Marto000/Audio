using AudioControl.Audio;
using AudioControl.Core;

namespace AudioControl.Tests;

public sealed partial class DuplicationEngineTests
{
    [Fact]
    public async Task MicrophoneAndDuplicationCanRunAndStopIndependently()
    {
        var duplicationBackend = new FakeBackend();
        var duplication = new DuplicationEngine(duplicationBackend);
        var microphone = new MicrophoneEngine(true, new CoexistenceBackend());
        try
        {
            await StartAll(duplication, 1);
            Assert.True(microphone.Start("mic"));
            using var timeout = new CancellationTokenSource(Timeout);
            while (microphone.Snapshot.State == MicrophoneState.Preparing)
                await Task.Delay(5, timeout.Token);
            Assert.Equal(MicrophoneState.Capturing, microphone.Snapshot.State);
            await microphone.CloseAsync().WaitAsync(Timeout);
            Assert.Equal(DuplicationState.Running, duplication.Snapshot.State);
            foreach (var render in duplicationBackend.Renders.Values)
                Assert.Equal(0.1f, await render.Signal.Task.WaitAsync(Timeout), 6);
        }
        finally
        {
            await microphone.CloseAsync().WaitAsync(Timeout);
            await duplication.StopAsync().WaitAsync(Timeout);
        }
    }

    private sealed class CoexistenceBackend : IMicrophoneBackend
    {
        public IDisposable Acquire() => new Lease();

        private sealed class Lease : IDisposable
        {
            public void Dispose() { }
        }
        public IMicrophoneStream Open(string endpointId, CancellationToken cancellation) => new Stream();

        private sealed class Stream : IMicrophoneStream
        {
            public MicrophoneFormat Format => new(48000, 1, 16, 16, false);
            public int Capacity => 480;
            public void Start(CancellationToken cancellation) { }
            public void Wait(CancellationToken cancellation) => cancellation.WaitHandle.WaitOne(5);
            public MicrophonePacket Read(byte[] buffer) => default;
            public void Dispose() { }
        }
    }
}
