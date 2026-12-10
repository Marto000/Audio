using System.Runtime.InteropServices;
using AudioControl.Core;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using static AudioControl.Audio.CoreAudioInterop;

namespace AudioControl.Audio;

internal sealed class CoreAudioDeviceSource : IAudioDeviceSource
{
    private const int NotFound = unchecked((int)0x80070490);
    private const int NoInterface = unchecked((int)0x80004002);
    private const int NotImplemented = unchecked((int)0x80004001);
    private const uint InProcessServer = 1;
    private const uint ReadOnly = 0;
    private const short WideString = 31;

    private static readonly (Role Windows, AudioDeviceRoles App)[] Roles =
    [
        (Role.Console, AudioDeviceRoles.Console),
        (Role.Multimedia, AudioDeviceRoles.Multimedia),
        (Role.Communications, AudioDeviceRoles.Communications)
    ];

    private readonly CoreAudioInterop.IMMDeviceEnumerator enumerator;
    private readonly DeviceNotifications deviceNotifications;
    private readonly VolumeNotifications volumeNotifications;
    private readonly Action<string, Exception> report;
    private readonly Dictionary<string, VolumeSubscription> volumes = new(StringComparer.Ordinal);
    private bool deviceNotificationsRegistered;
    private bool disposed;
    private int topologyVersion;
    private int observedTopologyVersion;
    private AudioReadIssues issues;

    public CoreAudioDeviceSource(Action refresh, Action<string, Exception> report)
    {
        this.report = report;
        deviceNotifications = new DeviceNotifications(refresh, () =>
        {
            Interlocked.Increment(ref topologyVersion);
            refresh();
        });
        volumeNotifications = new VolumeNotifications(refresh);
        var type = Type.GetTypeFromCLSID(EnumeratorClass, throwOnError: true)!;
        enumerator = (CoreAudioInterop.IMMDeviceEnumerator)Activator.CreateInstance(type)!;
    }

    public AudioDeviceSnapshot Read()
    {
        issues = AudioReadIssues.None;
        if (!deviceNotificationsRegistered)
        {
            deviceNotificationsRegistered = TryRead("audio.device.subscribe",
                () => Check(enumerator.RegisterEndpointNotificationCallback(deviceNotifications)), AudioReadIssues.Polling);
        }

        var version = Volatile.Read(ref topologyVersion);
        if (version != observedTopologyVersion)
        {
            ReleaseVolumes();
            observedTopologyVersion = version;
        }

        var devices = new List<AudioDevice>();
        var active = new HashSet<string>(StringComparer.Ordinal);
        var outputs = TryRead("audio.enumerate.output", () => ReadDirection(DataFlow.Render, AudioDirection.Output, devices, active));
        var inputs = TryRead("audio.enumerate.input", () => ReadDirection(DataFlow.Capture, AudioDirection.Input, devices, active));
        if (!outputs && !inputs)
            issues |= AudioReadIssues.Unavailable;

        foreach (var id in volumes.Keys.Where(id => !active.Contains(id)).ToArray())
            ReleaseVolume(id);

        return new(devices.AsReadOnly(), issues);
    }

    private void ReadDirection(DataFlow flow, AudioDirection direction, List<AudioDevice> devices, HashSet<string> active)
    {
        var defaults = new Dictionary<string, AudioDeviceRoles>(StringComparer.Ordinal);
        foreach (var role in Roles)
        {
            TryRead("audio.default", () =>
            {
                var result = enumerator.GetDefaultAudioEndpoint(flow, role.Windows, out var device);
                if (result == NotFound)
                    return;

                Check(result);
                try
                {
                    var id = ReadId(device);
                    defaults[id] = defaults.GetValueOrDefault(id) | role.App;
                }
                finally { Release(device); }
            });
        }

        Check(enumerator.EnumAudioEndpoints(flow, DeviceState.All, out var collection));
        try
        {
            Check(collection.GetCount(out var count));
            for (uint index = 0; index < count; index++)
            {
                TryRead("audio.device.read", () =>
                {
                    Check(collection.Item(index, out var device));
                    try { devices.Add(ReadDevice(device, direction, defaults, active)); }
                    finally { Release(device); }
                });
            }
        }
        finally { Release(collection); }
    }

    private AudioDevice ReadDevice(CoreAudioInterop.IMMDevice device, AudioDirection direction,
        Dictionary<string, AudioDeviceRoles> defaults, HashSet<string> active)
    {
        var id = ReadId(device);
        var state = AudioDeviceState.Unknown;
        TryRead("audio.device.state", () =>
        {
            Check(device.GetState(out var windowsState));
            state = windowsState switch
            {
                DeviceState.Active => AudioDeviceState.Active,
                DeviceState.Disabled => AudioDeviceState.Disabled,
                DeviceState.Unplugged => AudioDeviceState.Disconnected,
                DeviceState.NotPresent => AudioDeviceState.NotPresent,
                _ => AudioDeviceState.Unknown
            };
        });

        string? name = null;
        TryRead("audio.device.name", () => name = ReadName(device));
        int? percent = null;
        bool? muted = null;
        if (state == AudioDeviceState.Active)
        {
            active.Add(id);
            if (TryRead("audio.volume.activate", () => EnsureVolume(device, id)) && volumes.TryGetValue(id, out var subscription))
            {
                if (!subscription.Registered)
                {
                    subscription.Registered = TryRead("audio.volume.subscribe",
                        () => Check(subscription.Volume.RegisterControlChangeNotify(volumeNotifications)), AudioReadIssues.Polling);
                }

                var levelRead = TryRead("audio.volume.level", () =>
                {
                    var result = subscription.Volume.GetMasterVolumeLevelScalar(out var scalar);
                    if (IsUnsupported(result))
                        return;
                    Check(result);
                    percent = AudioDeviceMonitor.ToPercent(scalar);
                });

                var muteRead = TryRead("audio.volume.mute", () =>
                {
                    var result = subscription.Volume.GetMute(out var value);
                    if (IsUnsupported(result))
                        return;
                    Check(result);
                    muted = value;
                });

                if (!levelRead || !muteRead || (percent is null && muted is null))
                    ReleaseVolume(id);
            }
        }

        return new(id, name, direction, state, defaults.GetValueOrDefault(id), percent, muted);
    }

    private void EnsureVolume(CoreAudioInterop.IMMDevice device, string id)
    {
        if (volumes.ContainsKey(id))
            return;

        var iid = typeof(CoreAudioInterop.IAudioEndpointVolume).GUID;
        var result = device.Activate(in iid, InProcessServer, 0, out var service);
        if (IsUnsupported(result))
            return;

        Check(result);
        try { volumes.Add(id, new((CoreAudioInterop.IAudioEndpointVolume)service)); }
        catch
        {
            Release(service);
            throw;
        }
    }

    private static string ReadId(CoreAudioInterop.IMMDevice device)
    {
        Check(device.GetId(out var id));
        try { return Marshal.PtrToStringUni(id) ?? throw new COMException("Missing endpoint ID."); }
        finally { Marshal.FreeCoTaskMem(id); }
    }

    private static string? ReadName(CoreAudioInterop.IMMDevice device)
    {
        Check(device.OpenPropertyStore(ReadOnly, out var store));
        try
        {
            var key = PropertyKeys.PKEY_Device_FriendlyName;
            var result = store.GetValue(in key, out var value);
            try
            {
                Check(result);
                return value.vt == WideString ? Marshal.PtrToStringUni(value.pointerValue) : null;
            }
            finally { PropVariantClear(ref value); }
        }
        finally { Release(store); }
    }

    private bool TryRead(string operation, Action action,
        AudioReadIssues failure = AudioReadIssues.PartialData | AudioReadIssues.Polling)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception error) when (AudioDeviceMonitor.IsReadFailure(error))
        {
            issues |= failure;
            report(operation, error);
            return false;
        }
    }

    private void ReleaseVolume(string id)
    {
        var subscription = volumes[id];
        volumes.Remove(id);
        try
        {
            if (subscription.Registered)
                TryRead("audio.volume.unsubscribe", () => Check(subscription.Volume.UnregisterControlChangeNotify(volumeNotifications)), AudioReadIssues.None);
        }
        finally { Release(subscription.Volume); }
    }

    private void ReleaseVolumes()
    {
        foreach (var id in volumes.Keys.ToArray())
            ReleaseVolume(id);
    }

    public void Dispose()
    {
        if (disposed)
            return;

        disposed = true;
        try { ReleaseVolumes(); }
        finally
        {
            try
            {
                if (deviceNotificationsRegistered)
                    TryRead("audio.device.unsubscribe", () => Check(enumerator.UnregisterEndpointNotificationCallback(deviceNotifications)), AudioReadIssues.None);
            }
            finally { Release(enumerator); }
        }
    }

    private static bool IsUnsupported(int result) => result is NoInterface or NotImplemented;
    private static void Check(int result) => Marshal.ThrowExceptionForHR(result, new nint(-1));
    private static void Release(object instance) => Marshal.ReleaseComObject(instance);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int PropVariantClear(ref PropVariant value);

    private sealed class VolumeSubscription(CoreAudioInterop.IAudioEndpointVolume volume)
    {
        public CoreAudioInterop.IAudioEndpointVolume Volume { get; } = volume;
        public bool Registered { get; set; }
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class DeviceNotifications(Action refresh, Action topologyChanged) : IMMNotificationClient
    {
        public void OnDeviceStateChanged(string deviceId, DeviceState newState) => topologyChanged();
        public void OnDeviceAdded(string deviceId) => topologyChanged();
        public void OnDeviceRemoved(string deviceId) => topologyChanged();
        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string deviceId) => refresh();
        public void OnPropertyValueChanged(string deviceId, PropertyKey key)
        {
            var name = PropertyKeys.PKEY_Device_FriendlyName;
            if (key.formatId == name.formatId && key.propertyId == name.propertyId)
                refresh();
        }
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class VolumeNotifications(Action refresh) : CoreAudioInterop.IAudioEndpointVolumeCallback
    {
        public int OnNotify(nint data)
        {
            refresh();
            return 0;
        }
    }
}
