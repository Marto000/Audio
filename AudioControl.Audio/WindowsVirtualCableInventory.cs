using System.Runtime.InteropServices;
using System.Text;
using AudioControl.Core;
using NAudio.CoreAudioApi;
using static AudioControl.Audio.CoreAudioInterop;
using static AudioControl.Audio.WindowsDuplicationBackend;

namespace AudioControl.Audio;

internal static class WindowsVirtualCableInventory
{
    private static readonly StringComparer Ids = StringComparer.OrdinalIgnoreCase;

    // Read the topology only. Proving a pin and an independent physical source requires
    // extra evidence from an approved variant. MMDevice display names supply neither.
    public static CableInventory Read(bool activeOnly = false, CableDriver? knownDriver = null)
    {
        Check(CoInitializeEx(0, 0));
        try
        {
            var enumerator = CreateEnumerator();
            try
            {
                List<CableEndpoint> endpoints = [];
                foreach (var flow in new[] { DataFlow.Render, DataFlow.Capture })
                {
                    var defaults = new Dictionary<string, AudioDeviceRoles>(Ids);
                    foreach (var (role, flag) in new[] { (Role.Console, AudioDeviceRoles.Console),
                        (Role.Multimedia, AudioDeviceRoles.Multimedia), (Role.Communications, AudioDeviceRoles.Communications) })
                    {
                        var result = enumerator.GetDefaultAudioEndpoint(flow, role, out var current);
                        if (result == unchecked((int)0x80070490))
                            continue;
                        Check(result);
                        try
                        {
                            var id = ReadEndpointId(current);
                            defaults[id] = defaults.GetValueOrDefault(id) | flag;
                        }
                        finally { Release(current); }
                    }

                    Check(enumerator.EnumAudioEndpoints(flow, activeOnly ? DeviceState.Active : DeviceState.All, out var devices));
                    try
                    {
                        Check(devices.GetCount(out var count));
                        for (uint i = 0; i < count; i++)
                        {
                            Check(devices.Item(i, out var device));
                            try
                            {
                                Check(device.GetState(out var state));
                                Check(((IMMEndpoint)device).GetDataFlow(out var direction));
                                if (direction != flow || (activeOnly && state != DeviceState.Active))
                                    throw new InvalidOperationException();
                                var mapped = state switch
                                {
                                    DeviceState.Active => AudioDeviceState.Active,
                                    DeviceState.Disabled => AudioDeviceState.Disabled,
                                    DeviceState.Unplugged => AudioDeviceState.Disconnected,
                                    DeviceState.NotPresent => AudioDeviceState.NotPresent,
                                    _ => AudioDeviceState.Unknown
                                };
                                var id = ReadEndpointId(device);
                                endpoints.Add(new(id, ParentOf(id), direction == DataFlow.Render ? AudioDirection.Output :
                                    AudioDirection.Input, mapped, defaults.GetValueOrDefault(id), Pin: null));
                            }
                            finally { Release(device); }
                        }
                    }
                    finally { Release(devices); }
                }

                CableDriver[] drivers = knownDriver is not null ? [knownDriver] :
                    endpoints.Select(e => e.Parent).Distinct(Ids)
                        .Where(parent => parent.StartsWith(@"ROOT\", StringComparison.OrdinalIgnoreCase))
                        .Select(ReadDriver).OfType<CableDriver>().ToArray();
                return new(true, endpoints, drivers);
            }
            finally { Release(enumerator); }
        }
        finally { CoUninitialize(); }
    }

    private static string ParentOf(string id)
    {
        var value = new StringBuilder(256);
        // Windows 11 SWD correlation is a prerequisite, never a fallback to a guessed pair.
        if (CM_Locate_DevNodeW(out var node, @"SWD\MMDEVAPI\" + id, 0) != 0 ||
            CM_Get_Parent(out var parent, node, 0) != 0 ||
            CM_Get_Device_IDW(parent, value, value.Capacity, 0) != 0)
            throw new InvalidOperationException();
        return value.ToString();
    }

    private static CableDriver? ReadDriver(string parent)
    {
        if (CM_Locate_DevNodeW(out var node, parent, 0) != 0)
            throw new InvalidOperationException();
        var provider = DriverProperty(node, 9);
        if (provider is not ("VB-Audio Software" or "Valve Corporation" or "AudioControl"))
            return null;

        var version = DriverProperty(node, 3);
        var matchingId = DriverProperty(node, 8);
        var inf = DriverProperty(node, 5);
        var info = new SignerInfo { Size = Marshal.SizeOf<SignerInfo>() };
        var signed = IsPublishedInf(inf) && SetupVerifyInfFileW(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF", inf), 0, ref info);
        return Version.TryParse(version, out var parsed) ? new(parent, provider, matchingId, parsed, inf, info.Signer ?? "", signed) : null;
    }

    internal static bool IsPublishedInf(string inf) =>
        inf.Length is >= 8 and <= 16 && inf.StartsWith("oem", StringComparison.OrdinalIgnoreCase) &&
        inf.EndsWith(".inf", StringComparison.OrdinalIgnoreCase) && inf[3..^4].All(char.IsAsciiDigit);

    private static string DriverProperty(uint node, uint property)
    {
        // devpkey.h: DEVPKEY_Device_DriverVersion, DriverInfPath, MatchingDeviceId, DriverProvider.
        var key = new PropertyKey { Format = new("a8b865dd-2e3d-4094-ad97-e593a70c75d6"), Id = property };
        var buffer = new byte[1024];
        int size = buffer.Length;
        if (CM_Get_DevNode_PropertyW(node, in key, out var type, buffer, ref size, 0) != 0 ||
            type != 0x12 || size < 4 || size > buffer.Length || size % 2 != 0 ||
            buffer[size - 1] != 0 || buffer[size - 2] != 0)
            return "";
        var value = Encoding.Unicode.GetString(buffer, 0, size - 2);
        return value.Contains('\0') ? "" : value;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey
    {
        public Guid Format;
        public uint Id;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SignerInfo
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string? Catalog;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string? Signer;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string? Version;
        public uint Score;
    }

    [DllImport("setupapi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern bool SetupVerifyInfFileW(string path, nint platform, ref SignerInfo info);

    [DllImport("cfgmgr32.dll", ExactSpelling = true)]
    private static extern uint CM_Get_DevNode_PropertyW(uint node, in PropertyKey key, out uint type,
        [Out] byte[] buffer, ref int size, uint flags);

    [DllImport("cfgmgr32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint CM_Locate_DevNodeW(out uint node, string id, uint flags);

    [DllImport("cfgmgr32.dll", ExactSpelling = true)]
    private static extern uint CM_Get_Parent(out uint parent, uint node, uint flags);

    [DllImport("cfgmgr32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_Device_IDW(uint node, StringBuilder id, int size, uint flags);
}
