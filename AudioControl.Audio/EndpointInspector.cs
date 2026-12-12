using System.Runtime.InteropServices;
using AudioControl.Core;
using static AudioControl.Audio.CoreAudioInterop;
using static AudioControl.Audio.WindowsDuplicationBackend;

namespace AudioControl.Audio;

// Read shared-mode metadata only. Never initialize a stream or request capture.
public static class EndpointInspector
{
    public static EndpointDiagnostics Read(string id)
    {
        Check(CoInitializeEx(0, 0));
        try
        {
            var enumerator = CreateEnumerator();
            IMMDevice device;
            try { Check(enumerator.GetDevice(id, out device)); }
            finally { Release(enumerator); }

            try
            {
                if (ReadEndpointId(device) != id)
                    return new();

                var iid = typeof(IAudioClient).GUID;
                Check(device.Activate(in iid, InProcessServer, 0, out var service));
                try
                {
                    var client = (IAudioClient)service;
                    int result = client.GetMixFormat(out var format);
                    try
                    {
                        var info = result < 0 ? new EndpointDiagnostics(ErrorCode: result) : Parse(format);
                        var period = client.GetDevicePeriod(out var normal, out var minimum);
                        return period < 0 ? info with { ErrorCode = info.ErrorCode ?? period } :
                            info with
                            {
                                DefaultPeriodMs = normal > 0 ? normal / 10000d : null,
                                MinimumPeriodMs = minimum > 0 ? minimum / 10000d : null
                            };
                    }
                    finally { Marshal.FreeCoTaskMem(format); }
                }
                finally { Release(service); }
            }
            finally { Release(device); }
        }
        finally { CoUninitialize(); }
    }

    internal static EndpointDiagnostics Parse(nint format)
    {
        if (format == 0)
            return new();

        var tag = (ushort)Marshal.ReadInt16(format);
        var bits = (ushort)Marshal.ReadInt16(format, 14);
        var valid = bits;
        var encoding = tag switch { 1 => "PCM", 3 => "IEEE Float", _ => $"0x{tag:X4}" };
        if (tag == 0xfffe)
        {
            if ((ushort)Marshal.ReadInt16(format, 16) < 22)
                return new();
            valid = (ushort)Marshal.ReadInt16(format, 18);
            encoding = Marshal.PtrToStructure<Guid>(format + 24).ToString() switch
            {
                "00000001-0000-0010-8000-00aa00389b71" => "PCM",
                "00000003-0000-0010-8000-00aa00389b71" => "IEEE Float",
                var subtype => subtype
            };
        }
        return new(Marshal.ReadInt32(format, 4), (ushort)Marshal.ReadInt16(format, 2), bits, valid, encoding);
    }
}
