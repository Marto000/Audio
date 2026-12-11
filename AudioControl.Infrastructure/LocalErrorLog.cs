using System.Diagnostics;
using System.IO;
using System.Text;
using AudioControl.Core;

namespace AudioControl.Infrastructure;

public sealed class LocalErrorLog(string directory)
{
    private const long MaximumBytes = 256 * 1024;
    private readonly object gate = new();

    public void Write(string operation, Exception error)
    {
        // Keep paths, exception messages and user data out of the log.
        Append($"{operation} {error.GetType().Name} 0x{error.HResult:X8}");
    }

    public void WriteDuplication(DuplicationDiagnostic item)
    {
        var fault = item.Fault;
        var code = fault.NativeCode is int native ? $"0x{native:X8}" : "-";
        var recovery = item.Recovered is bool recovered ? recovered.ToString() : "-";
        Append($"duplication {fault.Component}.{fault.Operation} {item.State} {fault.Error} {code} {item.Reason} recovery={recovery}");
    }

    private void Append(string detail)
    {
        var entry = $"{DateTimeOffset.UtcNow:O} {detail}{Environment.NewLine}";
        lock (gate)
        {
            try
            {
                Directory.CreateDirectory(directory);
                var path = Path.Combine(directory, "errors.log");
                var current = new FileInfo(path);
                if (current.Exists && current.Length + Encoding.UTF8.GetByteCount(entry) > MaximumBytes)
                    File.Move(path, Path.Combine(directory, "errors.previous.log"), overwrite: true);

                File.AppendAllText(path, entry);
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                Debug.WriteLine(entry);
            }
        }
    }
}
