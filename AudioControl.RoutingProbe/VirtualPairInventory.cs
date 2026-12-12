using System.Runtime.InteropServices;
using System.Text;
using NAudio.CoreAudioApi;
using static AudioControl.Audio.CoreAudioInterop;
using static AudioControl.Audio.WindowsDuplicationBackend;

namespace AudioControl.RoutingProbe;

internal sealed record VirtualEndpoint(string Id, DataFlow Flow, string Parent, bool Default);
internal sealed record VirtualDriver(string Parent, string Provider, string Version, string MatchingId, bool Signed, string Signer);
internal sealed record VirtualPair(string Render, string Capture, VirtualDriver Driver)
{
    // The historical 4F test is scoped to one installation. Never infer a route from a display name.
    internal const string SteamParent = @"ROOT\SteamStreamingMicrophone\0000";
    internal const string SteamRender = "{0.0.0.00000000}.{8bc5389c-32d1-4487-ab1e-f136d6b5dbb9}";
    internal const string SteamCapture = "{0.0.1.00000000}.{47afa5d3-6bfd-496b-9b5b-d7bdea27acc6}";

    public bool IsHistoricalPair => Render == SteamRender && Capture == SteamCapture &&
        Driver.Parent.Equals(SteamParent, StringComparison.OrdinalIgnoreCase) &&
        Driver.Provider == "Valve Corporation" && Driver.Version == "8.33.15.17" &&
        Driver.Signed && Driver.Signer == "Microsoft Windows Hardware Compatibility Publisher";
}

internal sealed record VirtualPairInventory(VirtualPair? Steam, int CableCandidates)
{
    private static readonly StringComparer Ids = StringComparer.OrdinalIgnoreCase;

    internal static VirtualPairInventory Evaluate(IReadOnlyList<VirtualEndpoint> active, IReadOnlyList<VirtualDriver> drivers)
    {
        if (active.Any(e => string.IsNullOrWhiteSpace(e.Id) || string.IsNullOrWhiteSpace(e.Parent)) ||
            active.Select(e => e.Id).Distinct(Ids).Count() != active.Count)
            throw new InvalidOperationException();

        VirtualPair? steam = null;
        var cables = 0;
        foreach (var group in active.GroupBy(e => e.Parent, Ids))
        {
            if (group.Count() != 2 || group.Any(e => e.Default) ||
                group.Count(e => e.Flow == DataFlow.Render) != 1 || group.Count(e => e.Flow == DataFlow.Capture) != 1)
                continue;
            var matches = drivers.Where(d => Ids.Equals(group.Key, d.Parent)).ToArray();
            if (matches is not [var driver] || !driver.Signed || string.IsNullOrWhiteSpace(driver.Signer) ||
                !Version.TryParse(driver.Version, out _))
                continue;

            var pair = new VirtualPair(group.Single(e => e.Flow == DataFlow.Render).Id,
                group.Single(e => e.Flow == DataFlow.Capture).Id, driver);
            if (pair.IsHistoricalPair)
                steam = pair;
            // Inventory only. These fields do not prove a cable or a particular channel mapping.
            if (driver.Parent.StartsWith(@"ROOT\", StringComparison.OrdinalIgnoreCase) &&
                driver.Provider == "VB-Audio Software" && Ids.Equals(driver.MatchingId, "VBAudioVACWDM"))
                cables++;
        }
        return new(steam, cables);
    }

    // Metadata only. Do not activate audio clients or open a property store for volume.
    public static VirtualPairInventory Read(VirtualDriver? duringProbe)
    {
        Check(CoInitializeEx(0, 0));
        try
        {
            var enumerator = CreateEnumerator();
            try
            {
                List<VirtualEndpoint> active = [];
                foreach (var flow in new[] { DataFlow.Render, DataFlow.Capture })
                {
                    var defaults = new HashSet<string>(Ids);
                    foreach (var role in new[] { Role.Console, Role.Multimedia, Role.Communications })
                    {
                        var result = enumerator.GetDefaultAudioEndpoint(flow, role, out var current);
                        if (result == unchecked((int)0x80070490))
                            continue;
                        Check(result);
                        try { defaults.Add(ReadEndpointId(current)); }
                        finally { Release(current); }
                    }

                    Check(enumerator.EnumAudioEndpoints(flow, DeviceState.Active, out var devices));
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
                                if (state != DeviceState.Active || direction != flow)
                                    throw new InvalidOperationException();
                                var id = ReadEndpointId(device);
                                active.Add(new(id, flow, ParentOf(id), defaults.Contains(id)));
                            }
                            finally { Release(device); }
                        }
                    }
                    finally { Release(devices); }
                }
                // Recheck topology and roles during the short marker without catalog I/O in the audio loop.
                if (duringProbe is not null)
                    return Evaluate(active, [duringProbe]);
                var drivers = active.Select(e => e.Parent).Distinct(Ids)
                    .Where(parent => parent.StartsWith(@"ROOT\", StringComparison.OrdinalIgnoreCase))
                    .Select(ReadDriver).OfType<VirtualDriver>().ToArray();
                return Evaluate(active, drivers);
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

    private static VirtualDriver? ReadDriver(string parent)
    {
        if (CM_Locate_DevNodeW(out var node, parent, 0) != 0)
            throw new InvalidOperationException();
        var provider = DriverProperty(node, 9);
        if (provider is not ("VB-Audio Software" or "Valve Corporation"))
            return null;

        var version = DriverProperty(node, 3);
        var matchingId = DriverProperty(node, 8);
        var inf = DriverProperty(node, 5);
        var info = new SignerInfo { Size = Marshal.SizeOf<SignerInfo>() };
        var signed = IsPublishedInf(inf) && SetupVerifyInfFileW(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF", inf), 0, ref info);
        return new(parent, provider, version, matchingId, signed, info.Signer ?? "");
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
