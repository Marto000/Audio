#if AUDIOCONTROL_VALIDATION
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace AudioControl.App;

internal static class EchoNative
{
    private delegate nint Create();
    private delegate void Free(nint handle);
    private delegate int ProcessFrame(nint handle, [In] float[] render, [In] float[] capture,
        [Out] float[] result, int count, int delayMs);

    internal static void Start()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "F13", "ac_aec3.dll");
        using var locked = File.OpenRead(path);
        if (!Environment.Is64BitProcess || Convert.ToHexString(SHA256.HashData(locked)) !=
            "9D84CB34868004C19B5579A4007EBFC3540A6117A93A1293051AF5C4DC2C087F")
            throw new InvalidDataException();
        var library = NativeLibrary.Load(path, typeof(EchoNative).Assembly, DllImportSearchPath.System32);
        try
        {
            T Export<T>(string name) where T : Delegate =>
                Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(library, name));
            var create = Export<Create>("ac_aec_create");
            var process = Export<ProcessFrame>("ac_aec_process");
            var free = Export<Free>("ac_aec_free");
            using var source = Console.OpenStandardInput();
            using var sink = Console.OpenStandardOutput();
            var render = new float[480];
            var mic = new float[480];
            var result = new float[480];
            nint state = 0;
            try
            {
                sink.WriteByte(1);
                sink.Flush();
                while (source.ReadByte() is int command && command >= 0)
                {
                    if (command == 2)
                    {
                        if (state != 0) free(state);
                        state = create();
                    }
                    if (state == 0 || command is not (1 or 2)) throw new InvalidDataException();
                    int delay = source.ReadByte();
                    source.ReadExactly(MemoryMarshal.AsBytes(render.AsSpan()));
                    source.ReadExactly(MemoryMarshal.AsBytes(mic.AsSpan()));
                    if (process(state, render, mic, result, 480, delay) != 0) throw new InvalidDataException();
                    sink.Write(MemoryMarshal.AsBytes(result.AsSpan()));
                    sink.Flush();
                }
            }
            finally { if (state != 0) free(state); }
        }
        finally { NativeLibrary.Free(library); }
    }
}
#endif
