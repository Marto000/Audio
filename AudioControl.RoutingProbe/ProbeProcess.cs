using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace AudioControl.RoutingProbe;

internal sealed record ProcessDetails(string? Name, string? Package, string? Aumid, bool Unpackaged = false);
internal readonly record struct ProcessSnapshot(ProcessLifetime Lifetime, ProcessDetails? Details = null);

internal static class ProbeProcess
{
    internal static ProcessSnapshot Read(uint pid, bool details = false, bool packageOnly = false)
    {
        const uint access = 0x1000 | 0x00100000; // Query limited information and synchronize.
        using var handle = OpenProcess(access, false, pid);
        if (handle.IsInvalid)
        {
            var code = Marshal.GetLastWin32Error();
            return new(new(code == 87 ? ProcessState.Exited : ProcessState.Inaccessible, HResult: Win32HResult(code)));
        }

        if (!GetProcessTimes(handle, out var creation, out _, out _, out _))
            return new(new(ProcessState.Inaccessible, HResult: Win32HResult(Marshal.GetLastWin32Error())));

        var metadata = details ? ReadDetails(handle) :
            packageOnly ? new(null, ReadAppModelString(handle, GetPackageFullName, out _), null) : null;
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
        var name = QueryFullProcessImageName(handle, 0, path, ref length) ? Path.GetFileName(path.ToString()) : null;
        var package = ReadAppModelString(handle, GetPackageFullName, out var packageResult);
        var aumid = ReadAppModelString(handle, GetApplicationUserModelId, out var aumidResult);
        return new(name, package, aumid, Unpackaged: packageResult == 15700 && aumidResult == 15703);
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
