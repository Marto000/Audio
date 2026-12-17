using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AudioControl.Audio;

// Only this background task touches the child or its blocking pipes.
internal sealed class EchoWorker : IDisposable
{
    private readonly CancellationTokenSource stop = new();
    private readonly AutoResetEvent pending = new(false);
    internal readonly EchoExchange Exchange;
    internal Task Completion { get; }

    internal EchoWorker(string? executable = null, Action<long, Process>? beforeSend = null)
    {
        Exchange = new(pending);
        executable ??= Path.Combine(AppContext.BaseDirectory, "AudioControl.App.exe");
        Completion = Task.Factory.StartNew(() => Serve(executable, beforeSend, stop.Token),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    private void Serve(string executable, Action<long, Process>? beforeSend, CancellationToken token)
    {
        var request = new byte[3842];
        var response = new float[480];
        var frames = MemoryMarshal.Cast<byte, float>(request.AsSpan(2));
        int failures = 0;
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var child = Process.Start(new ProcessStartInfo(executable, "--f13-worker")
                {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardInput = true, RedirectStandardOutput = true
                })!;
                void Kill()
                {
                    try { if (!child.HasExited) child.Kill(); }
                    catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                }
                using var shutdown = token.Register(Kill);
                using var timeout = new Timer(_ => Kill(), null, 5000, Timeout.Infinite);
                try
                {
                    var reader = child.StandardOutput.BaseStream;
                    var writer = child.StandardInput.BaseStream;
                    if (reader.ReadByte() != 1) throw new InvalidDataException();
                    timeout.Change(Timeout.Infinite, Timeout.Infinite);
                    long previous = -2;
                    int consecutive = 0;
                    while (!token.IsCancellationRequested)
                    {
                        long id = Exchange.Take(frames[..480], frames[480..], out int delay);
                        if (id < 0) { pending.WaitOne(50); continue; }
                        request[0] = id == previous + 1 ? (byte)1 : (byte)2;
                        request[1] = checked((byte)delay);
                        previous = id;
                        beforeSend?.Invoke(id, child);
                        timeout.Change(250, Timeout.Infinite);
                        writer.Write(request);
                        writer.Flush();
                        reader.ReadExactly(MemoryMarshal.AsBytes(response.AsSpan()));
                        timeout.Change(Timeout.Infinite, Timeout.Infinite);
                        if (!Array.TrueForAll(response, float.IsFinite)) throw new InvalidDataException();
                        Exchange.Reply(id, response);
                        if (++consecutive >= 100) failures = 0;
                    }
                }
                finally
                {
                    Kill();
                    child.WaitForExit(2000);
                }
            }
            catch (Exception e) when (e is IOException or InvalidOperationException or InvalidDataException
                or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
            {
                if (++failures >= 3 || token.WaitHandle.WaitOne(100 * failures)) break;
            }
        }
    }

    internal Task Released { get; private set; } = Task.CompletedTask;
    private int disposed;
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) == 0) Released = FinishAsync();
    }

    private async Task FinishAsync()
    {
        await stop.CancelAsync().ConfigureAwait(false);
        try { await Completion.ConfigureAwait(false); }
        finally
        {
            Exchange.Clear();
            pending.Dispose();
            stop.Dispose();
        }
    }
}
