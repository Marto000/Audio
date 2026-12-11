using System.Runtime.InteropServices;
using AudioControl.Core;
using static AudioControl.Audio.CoreAudioInterop;
using static AudioControl.Audio.WindowsDuplicationBackend;

namespace AudioControl.Audio;

// COM-visible callback contracts for the public activation API.
[ComVisible(true), Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IProcessAudioActivationCompletion
{
    [PreserveSig] int ActivateCompleted(nint operation);
}

[ComVisible(true), Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IProcessAudioActivationAgileObject { }

internal static class ProcessAudioActivation
{
    private const string VirtualRenderPath = @"VAD\Process_Loopback";
    private const ushort BlobVariant = 65;
    private static int pending;

    public static Task<IAudioClient> Begin(uint processId)
    {
        // The native API has no Cancel operation. Do not accumulate callbacks after abandoned requests.
        if (Interlocked.CompareExchange(ref pending, 1, 0) != 0)
            throw new DuplicationFailure(DuplicationError.Busy);

        var completion = new Completion();
        completion.Begin(processId);
        return completion.Result.Task;
    }

    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivationOperation
    {
        [PreserveSig] int GetActivateResult(out int activationResult, [MarshalAs(UnmanagedType.IUnknown)] out object? client);
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    internal sealed class Completion : IProcessAudioActivationCompletion, IProcessAudioActivationAgileObject
    {
        private readonly object gate = new();
        private nint payload;
        private nint blob;
        private nint retainedOperation;
        private bool callbackReceived;
        private bool returned;
        private IAudioClient? client;
        private Exception? error;

        public TaskCompletionSource<IAudioClient> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Begin(uint processId)
        {
            nint ccw = 0;
            nint operation = 0;
            Exception? failure = null;
            try
            {
                payload = Marshal.AllocCoTaskMem(Marshal.SizeOf<ActivationParameters>());
                Marshal.StructureToPtr(new ActivationParameters { Type = 1, ProcessId = processId, IncludeMode = 0 }, payload, false);
                blob = Marshal.AllocCoTaskMem(Marshal.SizeOf<ActivationBlob>());
                Marshal.StructureToPtr(new ActivationBlob { VariantType = BlobVariant,
                    Size = Marshal.SizeOf<ActivationParameters>(), Data = payload }, blob, false);
                ccw = Marshal.GetComInterfaceForObject(this, typeof(IProcessAudioActivationCompletion));
                var iid = typeof(IAudioClient).GUID;
                CheckEndpoint(ActivateAudioInterfaceAsync(VirtualRenderPath, in iid, blob, ccw, out operation),
                    DuplicationError.SourceDisconnected, DuplicationError.ProcessActivationFailed);
            }
            catch (Exception exception) { failure = exception is DuplicationFailure ? exception : new DuplicationFailure(DuplicationError.ProcessActivationFailed, exception); }
            finally
            {
                if (ccw != 0)
                    Marshal.Release(ccw);
                lock (gate)
                {
                    retainedOperation = operation;
                    returned = true;
                    if (failure is not null && !callbackReceived)
                    {
                        error = failure;
                        callbackReceived = true;
                    }
                    FinishIfComplete();
                }
            }
        }

        public int ActivateCompleted(nint operation)
        {
            IAudioClient? acquired = null;
            Exception? failure = null;
            try
            {
                var wrapper = Marshal.GetObjectForIUnknown(operation);
                object? value = null;
                try
                {
                    Check(((IActivationOperation)wrapper).GetActivateResult(out var result, out value));
                    CheckEndpoint(result, DuplicationError.SourceDisconnected, DuplicationError.ProcessActivationFailed);
                    acquired = (IAudioClient)(value ?? throw new COMException("Missing audio client."));
                    value = null;
                }
                finally
                {
                    if (value is not null)
                        Release(value);
                    Release(wrapper);
                }
            }
            catch (Exception exception) { failure = exception is DuplicationFailure ? exception : new DuplicationFailure(DuplicationError.ProcessActivationFailed, exception); }

            lock (gate)
            {
                if (callbackReceived)
                {
                    if (acquired is not null)
                        Release(acquired);
                    return 0;
                }
                client = acquired;
                error = failure;
                callbackReceived = true;
                FinishIfComplete();
            }
            return 0;
        }

        private void FinishIfComplete()
        {
            if (!returned || !callbackReceived)
                return;
            if (retainedOperation != 0)
                Marshal.Release(retainedOperation);
            Marshal.FreeCoTaskMem(blob);
            Marshal.FreeCoTaskMem(payload);
            blob = payload = retainedOperation = 0;
            Volatile.Write(ref pending, 0);

            if (error is not null)
                Result.TrySetException(error);
            else
                Result.TrySetResult(client!);
            client = null;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ActivationParameters
    {
        public int Type;
        public uint ProcessId;
        public int IncludeMode;
    }

    // VT_BLOB in the x64 PROPVARIANT union.
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    internal struct ActivationBlob
    {
        [FieldOffset(0)] public ushort VariantType;
        [FieldOffset(8)] public int Size;
        [FieldOffset(16)] public nint Data;
    }

    [DllImport("Mmdevapi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int ActivateAudioInterfaceAsync(string path, in Guid iid, nint parameters,
        nint handler, out nint operation);
}
