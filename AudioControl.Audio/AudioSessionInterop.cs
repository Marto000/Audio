using System.Runtime.InteropServices;
using NAudio.CoreAudioApi.Interfaces;

namespace AudioControl.Audio;

// Public Windows SDK contracts. Reserved slots preserve the layout of unused methods.
internal static class AudioSessionInterop
{
    internal delegate int ReadNativeString(out nint value);

    internal static string? ReadString(ReadNativeString read)
    {
        var result = read(out var value);
        try { return result >= 0 ? Marshal.PtrToStringUni(value) : null; }
        finally { Marshal.FreeCoTaskMem(value); }
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionManager2
    {
        void ReservedGetAudioSessionControl();
        void ReservedGetSimpleAudioVolume();
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
        [PreserveSig] int RegisterSessionNotification(IAudioSessionNotification callback);
        [PreserveSig] int UnregisterSessionNotification(IAudioSessionNotification callback);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, out nint session);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out AudioSessionState state);
        [PreserveSig] int GetDisplayName(out nint name);
        void ReservedSetDisplayName();
        void ReservedGetIconPath();
        void ReservedSetIconPath();
        void ReservedGetGroupingParam();
        void ReservedSetGroupingParam();
        [PreserveSig] int RegisterAudioSessionNotification(IAudioSessionEvents callback);
        [PreserveSig] int UnregisterAudioSessionNotification(IAudioSessionEvents callback);
        [PreserveSig] int GetSessionIdentifier(out nint id);
        [PreserveSig] int GetSessionInstanceIdentifier(out nint id);
        [PreserveSig] int GetProcessId(out uint id);
        [PreserveSig] int IsSystemSoundsSession();
    }

    [ComImport, Guid("641DD20B-4D41-49CC-ABA3-174B9477BB08"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionNotification
    {
        [PreserveSig] int OnSessionCreated(nint session);
    }

    [ComImport, Guid("24918ACC-64B3-37C1-8CA9-74A66E9957A8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionEvents
    {
        [PreserveSig] int OnDisplayNameChanged(nint name, nint context);
        [PreserveSig] int OnIconPathChanged(nint path, nint context);
        [PreserveSig] int OnSimpleVolumeChanged(float volume, [MarshalAs(UnmanagedType.Bool)] bool muted, nint context);
        [PreserveSig] int OnChannelVolumeChanged(uint count, nint volumes, uint changed, nint context);
        [PreserveSig] int OnGroupingParamChanged(nint group, nint context);
        [PreserveSig] int OnStateChanged(AudioSessionState state);
        [PreserveSig] int OnSessionDisconnected(AudioSessionDisconnectReason reason);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ISimpleAudioVolume
    {
        [PreserveSig] int SetMasterVolume(float volume, in Guid context);
        [PreserveSig] int GetMasterVolume(out float volume);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool muted, in Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioMeterInformation
    {
        [PreserveSig] int GetPeakValue(out float peak);
    }
}
