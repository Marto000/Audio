using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using AudioControl.Core;

namespace AudioControl.App;

internal sealed class RoutingProcessClient : IApplicationRouting
{
    private readonly Func<RoutingRequest, CancellationToken, Task<RoutingResult>> exchange;
    private readonly TimeSpan timeout;
    private readonly SemaphoreSlim pending = new(1, 1);

    internal RoutingProcessClient(bool trialEnabled,
        Func<RoutingRequest, CancellationToken, Task<RoutingResult>>? exchange = null, TimeSpan? timeout = null)
    {
        TrialEnabled = trialEnabled;
        this.exchange = exchange ?? ExchangeAsync;
        this.timeout = timeout ?? TimeSpan.FromSeconds(8);
    }

    public bool TrialEnabled { get; }

    public async Task<RoutingResult> ExecuteAsync(RoutingRequest request, CancellationToken token)
    {
        if (request.Kind == RoutingRequestKind.Apply && !TrialEnabled)
            return new(RoutingStatus.Disabled);
        await pending.WaitAsync(token).ConfigureAwait(false);
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(timeout);
            try { return await Task.Run(() => exchange(request, deadline.Token), deadline.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                return new(RoutingStatus.Timeout);
            }
            catch (Exception error) when (error is IOException or Win32Exception or JsonException or InvalidOperationException)
            {
                return new(RoutingStatus.Failed);
            }
        }
        finally { pending.Release(); }
    }

    private async Task<RoutingResult> ExchangeAsync(RoutingRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var info = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "AudioControl.RoutingProbe.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true
        };
        info.ArgumentList.Add("--routing-ipc");
        if (TrialEnabled)
            info.ArgumentList.Add("--trial");

        using var job = RoutingHelperJob.Create();
        using var child = Process.Start(info) ?? throw new InvalidOperationException("Routing helper not started.");
        try
        {
            // The helper waits for stdin. Bind its lifetime before sending any request.
            RoutingHelperJob.Attach(job, child.SafeHandle);
            using var cancellation = token.Register(job.Dispose);
            await RoutingWire.WriteAsync(child.StandardInput, request, token).ConfigureAwait(false);
            child.StandardInput.Close();
            var response = await RoutingWire.ReadAsync<RoutingResult>(child.StandardOutput, token).ConfigureAwait(false);
            await child.WaitForExitAsync(token).ConfigureAwait(false);
            return child.ExitCode == 0 && response is not null ? response : new(RoutingStatus.Failed);
        }
        catch (Exception error) when (token.IsCancellationRequested && error is IOException or JsonException or InvalidOperationException)
        {
            throw new OperationCanceledException(null, error, token);
        }
        finally
        {
            job.Dispose();
            Terminate(child);
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            try { await child.WaitForExitAsync(cleanup.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }
    }

    private static void Terminate(Process child)
    {
        try
        {
            if (!child.HasExited)
                child.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException) { } // The child exited between the check and the kill.
        catch (Win32Exception) { }
    }
}
