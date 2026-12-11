using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using AudioControl.Core;
using Microsoft.Win32.SafeHandles;
using static AudioControl.Infrastructure.WindowsAudioProcessResolver;

namespace AudioControl.Infrastructure;

public sealed class WindowsProcessLoopbackGuard : IProcessLoopbackGuard
{
    private const uint StillRunning = 258;
    private const int NoPackage = 15700;
    private const int NoApplication = 15703;

    public IProcessLoopbackLease? Open(ProcessLoopbackIdentity identity)
    {
        if (identity.ProcessId == (uint)Environment.ProcessId)
            return null;

        var handle = OpenProcess(QueryLimitedInformation | Synchronize, false, identity.ProcessId);
        if (handle.IsInvalid)
        {
            var code = Marshal.GetLastWin32Error();
            handle.Dispose();
            if (code == 5)
                throw new UnauthorizedAccessException("Process query denied.", new Win32Exception(code));
            return null;
        }
        var lease = new ProcessLease(handle, identity);
        try
        {
            if (lease.IsCurrent)
                return lease;
        }
        catch
        {
            lease.Dispose();
            throw;
        }

        lease.Dispose();
        return null;
    }

    private sealed class ProcessLease(SafeWaitHandle handle, ProcessLoopbackIdentity selected) : IProcessLoopbackLease
    {
        public bool IsCurrent
        {
            get
            {
                if (handle.IsInvalid || WaitForSingleObject(handle, 0) != StillRunning ||
                    !GetProcessTimes(handle, out var created, out _, out _, out _) || created != selected.CreationTime)
                    return false;

                uint length = 0;
                if (GetPackageFamilyName(handle, ref length, 0) != NoPackage)
                    return false;
                length = 0;
                if (GetApplicationUserModelId(handle, ref length, 0) is not (NoPackage or NoApplication))
                    return false;

                var path = ReadPath(handle);
                return path is not null && IsLocal(path) && !ProcessLoopbackCatalog.IsOwnExecutable(path) &&
                    StringComparer.Ordinal.Equals("exe:" + Path.GetFullPath(path).ToUpperInvariant(), selected.ExecutableKey) &&
                    WaitForSingleObject(handle, 0) == StillRunning;
            }
        }

        public IReadOnlySet<uint>? ReadTree()
        {
            var own = (uint)Environment.ProcessId;
            if (!TryReadParents(out var parents) || !ProcessLoopbackCatalog.IsOutsideOwnAncestry(
                    selected.ProcessId, selected.CreationTime, own, parents, ReadCreation))
                return null;

            return ProcessLoopbackCatalog.ResolveTree(selected.ProcessId, own, parents);
        }

        public void Dispose() => handle.Dispose();
    }

    private static long? ReadCreation(uint processId)
    {
        using var handle = OpenProcess(QueryLimitedInformation, false, processId);
        return !handle.IsInvalid && GetProcessTimes(handle, out var created, out _, out _, out _) ? created : null;
    }

    private static bool TryReadParents(out Dictionary<uint, uint> parents)
    {
        const uint snapshotProcesses = 2;
        const int noMoreFiles = 18;
        parents = new();
        using var snapshot = CreateToolhelp32Snapshot(snapshotProcesses, 0);
        if (snapshot.IsInvalid)
            return false;

        var entry = new ProcessEntry { Size = (uint)Marshal.SizeOf<ProcessEntry>() };
        if (!Process32First(snapshot, ref entry))
            return false;

        do { parents[entry.ProcessId] = entry.ParentProcessId; }
        while (Process32Next(snapshot, ref entry));
        return Marshal.GetLastWin32Error() == noMoreFiles;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry
    {
        public uint Size, Usage, ProcessId;
        public nuint DefaultHeap;
        public uint ModuleId, Threads, ParentProcessId;
        public int Priority;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string Executable;
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint WaitForSingleObject(SafeWaitHandle handle, uint timeout);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern int GetPackageFamilyName(SafeWaitHandle process, ref uint length, nint name);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern int GetApplicationUserModelId(SafeWaitHandle process, ref uint length, nint id);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", EntryPoint = "Process32FirstW", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32First(SafeFileHandle snapshot, ref ProcessEntry entry);

    [DllImport("kernel32.dll", EntryPoint = "Process32NextW", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32Next(SafeFileHandle snapshot, ref ProcessEntry entry);
}
