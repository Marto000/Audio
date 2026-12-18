using System.Buffers.Binary;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;
using AudioControl.Core;
using static AudioControl.Audio.VirtualDriverProtocol;

namespace AudioControl.Audio;

internal readonly record struct DriverStatus(uint Flags, ulong Instance, ulong Generation, int Credits, int Queued,
    ulong Position, ulong Time, ulong Accepted, ulong Published, ulong Dropped, ulong Deficit, ulong Rejected,
    ulong Skipped, ulong RouteUntil, ulong ProducerUntil)
{
    public bool Running => (Flags & 1) != 0;
    public bool Armed => (Flags & 2) != 0;

    public static bool TryRead(ReadOnlySpan<byte> bytes, out DriverStatus status)
    {
        status = default;
        if (bytes.Length != StatusBytes || BinaryPrimitives.ReadUInt16LittleEndian(bytes) != VirtualDriverProtocol.Version ||
            BinaryPrimitives.ReadUInt16LittleEndian(bytes[2..]) != StatusBytes)
            return false;
        var flags = BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]);
        var instance = Read64(bytes, 8);
        var generation = Read64(bytes, 16);
        var credits = BinaryPrimitives.ReadUInt32LittleEndian(bytes[24..]);
        var pending = BinaryPrimitives.ReadUInt32LittleEndian(bytes[28..]);
        var time = Read64(bytes, 40);
        var route = Read64(bytes, 96);
        var lease = Read64(bytes, 104);
        if (flags > 3 || instance == 0 || credits > 960 || pending > 960 || credits % 480 != 0 ||
            credits + pending > 960 || time == 0 ||
            ((flags & 2) != 0 ? (flags & 1) == 0 || generation == 0 || pending < 2 - credits / FramesPerPacket ||
                route <= time || route - time > RouteLease || lease <= time || lease - time > ProducerLease :
                credits != 0 || pending != 0 || route != 0 || lease != 0))
            return false;
        status = new(flags, instance, generation, (int)credits, (int)pending, Read64(bytes, 32), time,
            Read64(bytes, 48), Read64(bytes, 56), Read64(bytes, 64), Read64(bytes, 72),
            Read64(bytes, 80), Read64(bytes, 88), route, lease);
        return true;
    }

    private static ulong Read64(ReadOnlySpan<byte> bytes, int offset) =>
        BinaryPrimitives.ReadUInt64LittleEndian(bytes[offset..]);
}

internal interface IDriverConnection : IDisposable
{
    DriverStatus Call(VirtualDriverOperation operation, VirtualDriverMessage message = default,
        ReadOnlySpan<byte> pcm = default);
}

// An already connected pipe handle alone cannot create a fresh authenticated
// message once the key has been established. Keep the key and hash private to
// this connection, and never retry a failed request/counter.
internal sealed class DriverConnectionProof : IDisposable
{
    public const int Bytes = 32;
    private IncrementalHash? hash;
    private ulong counter;
    private bool disposed;

    public void Append(Span<byte> message, int length)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (length <= 0 || length > DriverPipeClient.RequestBytes || message.Length - length < Bytes || counter == ulong.MaxValue)
        {
            Dispose();
            throw new VirtualMicrophoneFailure(VirtualMicrophoneError.Protocol);
        }
        var trailer = message.Slice(length, Bytes);
        try
        {
            if (hash is null)
            {
                // Generate directly in the pinned outbound buffer, after server verification.
                RandomNumberGenerator.Fill(trailer);
                hash = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, trailer);
                return;
            }
            Span<byte> count = stackalloc byte[8];
            BinaryPrimitives.WriteUInt64LittleEndian(count, ++counter);
            hash.AppendData(count);
            hash.AppendData(message[..length]);
            if (!hash.TryGetHashAndReset(trailer, out var written) || written != Bytes)
                throw new VirtualMicrophoneFailure(VirtualMicrophoneError.Protocol);
        }
        catch
        {
            CryptographicOperations.ZeroMemory(trailer);
            Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        disposed = true;
        hash?.Dispose();
        hash = null;
    }
}

// IPC preserves D2's binary request and reply. Each message is prefixed by one LE uint32
// (operation or result). Only the render owner performs IPC. A failed opening is never retried.
internal sealed class DriverPipeClient : IDriverConnection
{
    internal const string ServiceName = "AudioControlVirtualBroker";
    internal const string PipePath = @"\\.\pipe\AudioControl.VirtualBroker.v2";
    internal const int Prefix = 4;
    internal const int RequestBytes = Prefix + MaximumBytes;
    internal const int ReplyBytes = Prefix + StatusBytes;
    private readonly byte[] request = GC.AllocateArray<byte>(RequestBytes + DriverConnectionProof.Bytes, pinned: true);
    private readonly byte[] reply = new byte[ReplyBytes];
    private readonly CancellationTokenSource lifetime;
    private readonly NamedPipeClientStream pipe;
    private readonly SafeProcessHandle server;
    private readonly DriverConnectionProof proof;
    private bool initial = true;
    private bool disposed;

    public DriverPipeClient(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // FILE_READ/WRITE_DATA and attributes, READ_CONTROL, SYNCHRONIZE.
        // No FILE_CREATE_PIPE_INSTANCE. Dynamic impersonation tracks the writer's token.
        var handle = CreateFileW(PipePath, 0x0012018B, 0, 0, 3,
            0x40000000 | 0x00100000 | 0x00020000 | 0x00040000, 0);
        if (handle.IsInvalid)
        {
            handle.Dispose();
            throw new VirtualMicrophoneFailure(VirtualMicrophoneError.BrokerUnavailable);
        }
        SafeProcessHandle? process = null;
        DriverConnectionProof? connectionProof = null;
        CancellationTokenSource? connectionLifetime = null;
        NamedPipeClientStream? stream = null;
        try
        {
            uint mode = 2; // PIPE_READMODE_MESSAGE
            if (!SetNamedPipeHandleState(handle, ref mode, 0, 0))
                throw new VirtualMicrophoneFailure(VirtualMicrophoneError.Authorization);
            process = VerifyServer(handle);
            token.ThrowIfCancellationRequested();
            stream = new NamedPipeClientStream(PipeDirection.InOut, true, true, handle);
            stream.ReadMode = PipeTransmissionMode.Message;
            connectionProof = new DriverConnectionProof();
            connectionLifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
            pipe = stream;
            lifetime = connectionLifetime;
            proof = connectionProof;
            server = process;
        }
        catch
        {
            connectionLifetime?.Dispose();
            connectionProof?.Dispose();
            stream?.Dispose();
            process?.Dispose();
            handle.Dispose();
            throw;
        }
    }

    private static SafeProcessHandle VerifyServer(SafePipeHandle pipeHandle)
    {
        if (!GetNamedPipeServerProcessId(pipeHandle, out var pid) || pid == 0 ||
            !GetNamedPipeServerSessionId(pipeHandle, out var session) || session != 0)
            throw new VirtualMicrophoneFailure(VirtualMicrophoneError.Authorization);
        using var manager = OpenSCManagerW(null, null, 1);
        if (manager.IsInvalid)
            throw new VirtualMicrophoneFailure(VirtualMicrophoneError.Authorization);
        using var service = OpenServiceW(manager, ServiceName, 0x0005); // QUERY_CONFIG | QUERY_STATUS
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "AudioControl", "VirtualLab", "AudioControl.VirtualBroker.exe");
        if (service.IsInvalid || !ServiceMatches(service, pid) || !ServiceConfigurationMatches(service, path))
            throw new VirtualMicrophoneFailure(VirtualMicrophoneError.Authorization);
        var process = OpenProcess(0x00101000, false, pid); // SYNCHRONIZE | QUERY_LIMITED_INFORMATION
        try
        {
            var image = new StringBuilder(1024);
            var length = (uint)image.Capacity;
            if (process.IsInvalid || !QueryFullProcessImageNameW(process, 0, image, ref length) ||
                !StringComparer.OrdinalIgnoreCase.Equals(image.ToString(), path) ||
                WaitForSingleObject(process, 0) != 258 || !ServiceMatches(service, pid) ||
                !GetNamedPipeServerProcessId(pipeHandle, out var repeated) || repeated != pid)
                throw new VirtualMicrophoneFailure(VirtualMicrophoneError.Authorization);
            return process;
        }
        catch { process.Dispose(); throw; }
    }

    private static bool ServiceMatches(ScHandle service, uint pid) =>
        QueryServiceStatusEx(service, 0, out var status, (uint)Marshal.SizeOf<ServiceStatus>(), out _) &&
        status.Type == 0x10 && status.State == 4 && status.Pid == pid;

    private static bool ServiceConfigurationMatches(ScHandle service, string path)
    {
        var buffer = Marshal.AllocHGlobal(4096);
        try
        {
            if (!QueryServiceConfigW(service, buffer, 4096, out _))
                return false;
            var config = Marshal.PtrToStructure<ServiceConfig>(buffer);
            return MatchesConfiguration(config.Type, config.Start, Marshal.PtrToStringUni(config.Binary),
                Marshal.PtrToStringUni(config.Account), path);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    internal static bool MatchesConfiguration(uint type, uint start, string? binary, string? account, string path) =>
        type == 0x10 && start == 3 && StringComparer.OrdinalIgnoreCase.Equals(binary, $"\"{path}\"") &&
        StringComparer.OrdinalIgnoreCase.Equals(account, @"NT AUTHORITY\LocalService");

    public DriverStatus Call(VirtualDriverOperation operation, VirtualDriverMessage message = default,
        ReadOnlySpan<byte> pcm = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        try
        {
            lifetime.Token.ThrowIfCancellationRequested();
            if (WaitForSingleObject(server, 0) != 258)
                throw new VirtualMicrophoneFailure(VirtualMicrophoneError.BrokerUnavailable);
            BinaryPrimitives.WriteUInt32LittleEndian(request, (uint)operation);
            var count = Write(request.AsSpan(Prefix), message, pcm);
            if (!TryRead(operation, request.AsSpan(Prefix, count), out _))
                throw new VirtualMicrophoneFailure(VirtualMicrophoneError.Protocol);
            lifetime.CancelAfter(initial ? 2000 : 100);
            proof.Append(request, Prefix + count);
            var received = ExchangeAsync(Prefix + count + DriverConnectionProof.Bytes).GetAwaiter().GetResult();
            lifetime.CancelAfter(Timeout.Infinite);
            initial = false;
            if (received != ReplyBytes || !pipe.IsMessageComplete)
                throw new VirtualMicrophoneFailure(VirtualMicrophoneError.Protocol);
            var result = BinaryPrimitives.ReadUInt32LittleEndian(reply);
            if (result != 0)
                throw new VirtualMicrophoneFailure(result == 1 ? VirtualMicrophoneError.Authorization :
                    result == 3 ? VirtualMicrophoneError.BrokerUnavailable : VirtualMicrophoneError.Protocol);
            if (!DriverStatus.TryRead(reply.AsSpan(Prefix), out var status))
                throw new VirtualMicrophoneFailure(VirtualMicrophoneError.Protocol);
            return status;
        }
        catch (Exception failure) when (failure is IOException or OperationCanceledException or VirtualMicrophoneFailure or CryptographicException)
        {
            Dispose();
            if (failure is VirtualMicrophoneFailure)
                throw;
            throw new VirtualMicrophoneFailure(VirtualMicrophoneError.BrokerUnavailable);
        }
        finally { Array.Clear(request); Array.Clear(reply); }
    }

    private async Task<int> ExchangeAsync(int count)
    {
        try { await pipe.WriteAsync(request.AsMemory(0, count), lifetime.Token).ConfigureAwait(false); }
        finally
        {
            // Do not retain the plaintext key while waiting for the first reply.
            if (initial) CryptographicOperations.ZeroMemory(request.AsSpan(count - DriverConnectionProof.Bytes, DriverConnectionProof.Bytes));
        }
        return await pipe.ReadAsync(reply.AsMemory(), lifetime.Token).ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        pipe.Dispose(); // The broker closes the owned driver handle when the pipe disconnects.
        proof.Dispose();
        lifetime.Dispose();
        server.Dispose();
        Array.Clear(request);
        Array.Clear(reply);
    }

    internal static ulong Clock()
    {
        QueryInterruptTimePrecise(out var time);
        return time;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus
    {
        public uint Type, State, Accepted, Win32, Specific, Checkpoint, Hint, Pid, Flags;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceConfig
    {
        public uint Type, Start, Error;
        public nint Binary, Group;
        public uint Tag;
        public nint Dependencies, Account, Display;
    }
    private sealed class ScHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        private ScHandle() : base(true) { }
        protected override bool ReleaseHandle() => CloseServiceHandle(handle);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafePipeHandle CreateFileW(string path, uint access, uint share, nint security,
        uint disposition, uint flags, nint template);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetNamedPipeHandleState(SafePipeHandle handle, ref uint mode, nint count, nint timeout);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle handle, out uint pid);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerSessionId(SafePipeHandle handle, out uint session);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool QueryFullProcessImageNameW(SafeProcessHandle process, uint flags, StringBuilder name, ref uint size);
    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(SafeProcessHandle process, uint milliseconds);
    [DllImport("kernel32.dll")]
    private static extern void QueryInterruptTimePrecise(out ulong time);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern ScHandle OpenSCManagerW(string? machine, string? database, uint access);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern ScHandle OpenServiceW(ScHandle manager, string name, uint access);
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool QueryServiceStatusEx(ScHandle service, int level, out ServiceStatus status, uint size, out uint needed);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool QueryServiceConfigW(ScHandle service, nint config, uint size, out uint needed);
    [DllImport("advapi32.dll")]
    private static extern bool CloseServiceHandle(nint handle);
}
