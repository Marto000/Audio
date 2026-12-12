using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using AudioControl.Core;
using Microsoft.Win32.SafeHandles;

namespace AudioControl.Infrastructure;

public sealed class WindowsAudioProcessResolver : IAudioProcessResolver
{
    internal const uint QueryLimitedInformation = 0x1000;
    internal const uint Synchronize = 0x00100000;
    private const uint FixedDrive = 3;
    private const int CacheCapacity = 64;
    private const int MaxIconBytes = 8192;

    private static readonly HashSet<string> SharedHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "ApplicationFrameHost", "backgroundTaskHost", "dllhost", "msedgewebview2",
        "rundll32", "RuntimeBroker", "svchost", "taskhostw", "WWAHost"
    };

    private readonly Dictionary<FileIdentity, FilePresentation> cache = new();
    private readonly Queue<FileIdentity> age = new();

    public IAudioProcessObservation? Observe(uint processId, Action exited)
    {
        var handle = OpenProcess(QueryLimitedInformation | Synchronize, false, processId);
        var canWait = !handle.IsInvalid;
        if (!canWait)
        {
            handle.Dispose();
            handle = OpenProcess(QueryLimitedInformation, false, processId);
        }

        try
        {
            if (handle.IsInvalid || !GetProcessTimes(handle, out var created, out _, out _, out _))
                return null;

            var path = ReadPath(handle);
            var appId = ReadAppId(handle);
            var stem = path is null ? null : Path.GetFileNameWithoutExtension(path);
            var sharedHost = stem is not null && SharedHosts.Contains(stem);
            var localPath = IsLocal(path) ? path : null;
            var key = appId is not null ? "app:" + appId : sharedHost ? "" :
                localPath is not null ? "exe:" + Path.GetFullPath(localPath).ToUpperInvariant() : $"process:{processId}:{created:X}";
            var display = localPath is not null ? ReadFilePresentation(localPath, stem) : new(stem, []);
            var identity = new AudioApplicationIdentity(key, display.Name, display.Icon);
            if (!canWait)
                return new ProcessObservation(identity, created);

            var observation = new ProcessObservation(identity, created, handle, exited);
            handle = null!; // The wait handle now owns the process reference.
            return observation;
        }
        finally { handle?.Dispose(); }
    }

    private FilePresentation ReadFilePresentation(string path, string? fallback)
    {
        var fingerprint = new FileIdentity(path.ToUpperInvariant(), File.GetLastWriteTimeUtc(path));
        if (cache.TryGetValue(fingerprint, out var existing))
            return existing;

        string? description;
        try { description = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception)
        {
            description = null;
        }

        var display = new FilePresentation(string.IsNullOrWhiteSpace(description) ? fallback : description, ReadIcon(path));
        if (cache.Count == CacheCapacity)
            cache.Remove(age.Dequeue());

        cache.Add(fingerprint, display);
        age.Enqueue(fingerprint);
        return display;
    }

    private static byte[] ReadIcon(string path)
    {
        _ = ExtractIconEx(path, 0, 0, out var icon, 1);
        if (icon == 0)
            return [];

        try
        {
            var bitmap = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(16, 16));
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            return stream.Length <= MaxIconBytes ? stream.ToArray() : [];
        }
        catch (Exception error) when (error is ArgumentException or IOException or InvalidOperationException or NotSupportedException or COMException)
        {
            return [];
        }
        finally { _ = DestroyIcon(icon); }
    }

    internal static string? ReadPath(SafeWaitHandle handle)
    {
        var path = new StringBuilder(1024);
        var count = path.Capacity;
        if (QueryFullProcessImageName(handle, 0, path, ref count))
            return path.ToString();

        if (Marshal.GetLastWin32Error() != 122)
            return null;

        path.EnsureCapacity(32768);
        count = path.Capacity;
        return QueryFullProcessImageName(handle, 0, path, ref count) ? path.ToString() : null;
    }

    private static string? ReadAppId(SafeWaitHandle handle)
    {
        var id = new StringBuilder(256);
        var size = (uint)id.Capacity;
        return GetApplicationUserModelId(handle, ref size, id) == 0 && id.Length > 0 ? id.ToString() : null;
    }

    internal static bool IsLocal(string? path)
    {
        if (path is not { Length: > 3 } || !char.IsAsciiLetter(path[0]) || path[1] != ':' ||
            path[2] != Path.DirectorySeparatorChar || GetDriveType(path[..3]) != FixedDrive)
            return false;

        try
        {
            path = Path.GetFullPath(path);
            // Check each component before traversing it. A fixed drive can contain redirects.
            var separator = Path.DirectorySeparatorChar;
            for (var index = path.IndexOf(separator, 3); index >= 0; index = path.IndexOf(separator, index + 1))
            {
                if ((File.GetAttributes(path[..index]) & FileAttributes.ReparsePoint) != 0)
                    return false;
            }

            var attributes = File.GetAttributes(path);
            return (attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) == 0;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    private readonly record struct FileIdentity(string Path, DateTime WriteTimeUtc);
    private sealed record FilePresentation(string? Name, byte[] Icon);

    private sealed class ProcessObservation : IAudioProcessObservation
    {
        private readonly WaitHandle? wait;
        private readonly RegisteredWaitHandle? registration;
        private int hasExited;

        public long? CreationTime { get; }

        public ProcessObservation(AudioApplicationIdentity identity, long creation)
        {
            Identity = identity;
            CreationTime = creation;
        }

        public ProcessObservation(AudioApplicationIdentity identity, long creation, SafeWaitHandle handle, Action exited)
            : this(identity, creation)
        {
            wait = new ProcessWait(handle);
            try
            {
                if (wait.WaitOne(0))
                    hasExited = 1;
                else
                    registration = ThreadPool.RegisterWaitForSingleObject(wait, (_, _) =>
                    {
                        Volatile.Write(ref hasExited, 1);
                        exited();
                    }, null, Timeout.Infinite, executeOnlyOnce: true);
            }
            catch
            {
                wait.Dispose();
                throw;
            }
        }

        public AudioApplicationIdentity Identity { get; }
        public bool HasExited => Volatile.Read(ref hasExited) != 0;

        public void Dispose()
        {
            registration?.Unregister(null);
            wait?.Dispose();
        }
    }

    private sealed class ProcessWait : WaitHandle
    {
        public ProcessWait(SafeWaitHandle handle) => SafeWaitHandle = handle;
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    internal static extern SafeWaitHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetProcessTimes(SafeWaitHandle process, out long created, out long exited, out long kernel, out long user);

    [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(SafeWaitHandle process, uint flags, StringBuilder image, ref int length);

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int GetApplicationUserModelId(SafeWaitHandle process, ref uint length, StringBuilder id);

    [DllImport("kernel32.dll", EntryPoint = "GetDriveTypeW", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint GetDriveType(string root);

    [DllImport("shell32.dll", EntryPoint = "ExtractIconExW", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconEx(string file, int index, nint largeIcons, out nint smallIcon, uint count);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(nint icon);
}
