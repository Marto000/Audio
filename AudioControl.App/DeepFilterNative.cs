using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

#if AUDIOCONTROL_VALIDATION
namespace AudioControl.App;
#else
namespace AudioControl.Tests;
#endif

// Only the validation child and the opt-in offline tests may load this DLL.
internal static class DeepFilterNative
{
    private delegate nint CreateState([MarshalAs(UnmanagedType.LPUTF8Str)] string model, float limit);
    private delegate nuint FrameLength(nint state);
    private delegate float ProcessFrame(nint state, [In] float[] input, [Out] float[] output);
    private delegate void FreeState(nint state);

    internal static void Run(string root, string sha, int limit, Action<Action<float[], float[]>> test)
    {
#if AUDIOCONTROL_VALIDATION
        var model = Path.Combine(root, "DeepFilterNet3_onnx.tar.gz");
        var dll = Path.Combine(root, "df.dll");
#else
        var model = Path.Combine(root, "source/models/DeepFilterNet3_onnx.tar.gz");
        var target = Environment.GetEnvironmentVariable("AUDIOCONTROL_F12_MINIMAL") == "1" ? "minimal-target" : "target";
        var dll = Path.Combine(root, target, "x86_64-pc-windows-msvc/release/df.dll");
#endif
        using var weights = File.OpenRead(model);
        using var binary = File.OpenRead(dll);
        if (Convert.ToHexString(SHA256.HashData(weights)) != "C94D91F70911001C946E0FABB4AA9ADC37045F45A03B56008CB0C8244CB63616" ||
            !Convert.ToHexString(SHA256.HashData(binary)).Equals(sha, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Unverified F12 input.");
        var library = NativeLibrary.Load(dll, typeof(DeepFilterNative).Assembly, DllImportSearchPath.System32);
        try
        {
            T Export<T>(string name) where T : Delegate =>
                Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(library, name));
            var free = Export<FreeState>("df_free");
            var size = Export<FrameLength>("df_get_frame_length");
            var process = Export<ProcessFrame>("df_process_frame");
            var state = Export<CreateState>("df_create")(model, limit);
            if (state == 0) throw new InvalidDataException("No native state.");
            var owner = Environment.CurrentManagedThreadId;
            try
            {
                if (size(state) != 480) throw new InvalidDataException("Unexpected hop.");
                test((input, output) =>
                {
                    if (Environment.CurrentManagedThreadId != owner || state == 0)
                        throw new InvalidOperationException("Native session expired or used from another thread.");
                    if (input.Length != 480 || output.Length != 480 || ReferenceEquals(input, output))
                        throw new ArgumentException("Expected two independent mono frames.");
                    process(state, input, output);
                });
            }
            finally
            {
                var handle = state;
                state = 0;
                free(handle);
            }
        }
        finally { NativeLibrary.Free(library); }
    }

#if F12_WORKER || AUDIOCONTROL_VALIDATION
#if F12_WORKER
    public static void Main(string[] args) => Serve(Path.GetFullPath(args[0]), args[1]);
#else
    internal static void Start() => Serve(Path.Combine(AppContext.BaseDirectory, "F12"),
        "FCC68A1AB2EF9E1F718C2E4CBBA368842957379997F3F9FC5C33A6B18C795E66");
#endif

    private static void Serve(string root, string sha)
    {
        using var source = Console.OpenStandardInput();
        using var sink = Console.OpenStandardOutput();
        Run(root, sha, 6, process =>
        {
            var input = new float[480];
            var output = new float[480];
            sink.WriteByte(1);
            sink.Flush();
            while (source.ReadByte() == 1)
            {
                source.ReadExactly(MemoryMarshal.AsBytes(input.AsSpan()));
                process(input, output);
                if (!Array.TrueForAll(output, float.IsFinite)) throw new InvalidDataException();
                sink.Write(MemoryMarshal.AsBytes(output.AsSpan()));
                sink.Flush();
            }
        });
    }
#endif
}
