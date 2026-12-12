using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using AudioControl.Core;
using Microsoft.Win32.SafeHandles;

namespace AudioControl.RoutingProbe;

internal sealed record ProcessDetails(string? Name, string? Package, string? Aumid, bool Unpackaged = false,
    string? ImageHash = null);
internal readonly record struct ProcessSnapshot(ProcessLifetime Lifetime, ProcessDetails? Details = null);

internal static class ProbeProcess
{
    // Query limited information and synchronize. Keep the original process object during IPC.
    internal static SafeProcessHandle Open(uint pid) => OpenProcess(0x1000 | 0x00100000, false, pid);

    internal static ProcessSnapshot Read(uint pid, bool details = false)
    {
        using var handle = Open(pid);
        return Read(handle, details);
    }

    internal static ProcessSnapshot Read(SafeProcessHandle handle, bool details = false)
    {
        if (handle.IsInvalid)
        {
            var code = Marshal.GetLastWin32Error();
            return new(new(code == 87 ? ProcessState.Exited : ProcessState.Inaccessible, HResult: Win32HResult(code)));
        }

        if (!GetProcessTimes(handle, out var creation, out _, out _, out _))
            return new(new(ProcessState.Inaccessible, HResult: Win32HResult(Marshal.GetLastWin32Error())));

        var metadata = details ? ReadDetails(handle) : null;
        return WaitForSingleObject(handle, 0) switch
        {
            0 => new(new(ProcessState.Exited)),
            258 => new(new(ProcessState.Alive, creation), metadata),
            _ => new(new(ProcessState.Inaccessible, HResult: Win32HResult(Marshal.GetLastWin32Error())))
        };
    }

    private static ProcessDetails ReadDetails(SafeProcessHandle handle)
    {
        var path = new StringBuilder(32768);
        var length = (uint)path.Capacity;
        var image = QueryFullProcessImageName(handle, 0, path, ref length) ? path.ToString() : null;
        var hash = image is null ? null : RoutingIdentity.ExecutableHashFor("exe:" + Path.GetFullPath(image).ToUpperInvariant());
        var package = ReadAppModelString(handle, GetPackageFullName, out var packageResult);
        var aumid = ReadAppModelString(handle, GetApplicationUserModelId, out var aumidResult);
        return new(Path.GetFileName(image), package, aumid, Unpackaged: packageResult == 15700 && aumidResult == 15703,
            ImageHash: hash);
    }

    private static string? ReadAppModelString(SafeProcessHandle handle, ReadIdentity read, out int result)
    {
        uint length = 0;
        result = read(handle, ref length, null);
        if (result != 122 || length is 0 or > 32768)
            return null;

        var buffer = new StringBuilder((int)length);
        result = read(handle, ref length, buffer);
        return result == 0 && buffer.Length > 0 ? buffer.ToString() : null;
    }

    private static int? Win32HResult(int code) => code == 0 ? null : unchecked((int)0x80070000) | (code & 0xFFFF);

    private delegate int ReadIdentity(SafeProcessHandle process, ref uint length, StringBuilder? value);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint pid);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessTimes(SafeProcessHandle process, out long creation, out long exit,
        out long kernel, out long user);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern uint WaitForSingleObject(SafeProcessHandle handle, uint milliseconds);

    [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", ExactSpelling = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, StringBuilder path, ref uint length);

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int GetPackageFullName(SafeProcessHandle process, ref uint length, StringBuilder? value);

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int GetApplicationUserModelId(SafeProcessHandle process, ref uint length, StringBuilder? value);
}
