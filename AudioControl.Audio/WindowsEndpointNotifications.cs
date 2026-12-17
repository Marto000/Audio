using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using static AudioControl.Audio.CoreAudioInterop;
using static AudioControl.Audio.WindowsDuplicationBackend;

namespace AudioControl.Audio;

internal sealed class WindowsEndpointNotifications : IDisposable
{
    private const int NotFound = unchecked((int)0x80070490);
    private static int unavailable;
    private readonly CoreAudioInterop.IMMDeviceEnumerator enumerator;
    private readonly Notifications callback;
    private readonly nint callbackReference;
    private bool disposed;

    public WindowsEndpointNotifications(Action invalidate)
    {
        if (Volatile.Read(ref unavailable) != 0)
            throw new InvalidOperationException("An earlier endpoint notification could not be unregistered.");

        callback = new(invalidate);
        Check(CoInitializeEx(0, 0));
        try
        {
            enumerator = CreateEnumerator();
            try
            {
                // MMDevice does not AddRef when registering. Keep the CCW alive independently.
                callbackReference = Marshal.GetIUnknownForObject(callback);
                try { Check(enumerator.RegisterEndpointNotificationCallback(callback)); }
                catch
                {
                    Marshal.Release(callbackReference);
                    throw;
                }
            }
            catch
            {
                Release(enumerator);
                throw;
            }
        }
        catch
        {
            CoUninitialize();
            throw;
        }
    }

    // Called on the same COM owner as registration and outside every callback.
    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        try
        {
            var result = enumerator.UnregisterEndpointNotificationCallback(callback);
            if (result != NotFound)
                Check(result);
            Marshal.Release(callbackReference);
        }
        catch
        {
            // Registration could still be active. Keep its inert callback valid and
            // refuse further attempts rather than accumulating uncertain registrations.
            Volatile.Write(ref unavailable, 1);
            throw;
        }
        finally
        {
            try { Release(enumerator); }
            finally { CoUninitialize(); }
        }
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    internal sealed class Notifications(Action invalidate) : IMMNotificationClient
    {
        // An event can change a sibling pin or a default role, including removal of a default.
        // Leave topology and COM operations to the owner. The delegate only latches revocation.
        public void OnDeviceStateChanged(string deviceId, DeviceState newState) => invalidate();
        public void OnDeviceAdded(string deviceId) => invalidate();
        public void OnDeviceRemoved(string deviceId) => invalidate();
        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string deviceId) => invalidate();
        public void OnPropertyValueChanged(string deviceId, PropertyKey key) => invalidate();
    }
}
