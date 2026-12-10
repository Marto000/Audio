using AudioControl.Core;
using NAudio.CoreAudioApi;
using static AudioControl.Audio.CoreAudioInterop;

namespace AudioControl.Audio;

internal sealed class DefaultDeviceSession : IDefaultDeviceSession
{
    private const int NotFound = unchecked((int)0x80070490);
    private readonly PrivateEndpointPolicy policy;
    private readonly IMMDeviceEnumerator enumerator;

    public DefaultDeviceSession()
    {
        policy = new PrivateEndpointPolicy();
        try { enumerator = CreateEnumerator(); }
        catch
        {
            policy.Dispose();
            throw;
        }
    }

    public bool IsActive(string id, AudioDirection direction)
    {
        var result = enumerator.GetDevice(id, out var device);
        if (result == NotFound)
            return false;

        Check(result);
        try
        {
            Check(device.GetState(out var state));
            if (state != DeviceState.Active)
                return false;

            Check(((IMMEndpoint)device).GetDataFlow(out var flow));
            if (flow != Flow(direction))
                throw new NotSupportedException("The endpoint flow differs from the requested direction.");

            return true;
        }
        finally { Release(device); }
    }

    public string? ReadDefault(AudioDirection direction, AudioDeviceRoles role)
    {
        var result = enumerator.GetDefaultAudioEndpoint(Flow(direction), ToWindowsRole(role), out var device);
        if (result == NotFound)
            return null;

        Check(result);
        try { return ReadEndpointId(device); }
        finally { Release(device); }
    }

    public void SetDefault(string id, AudioDeviceRoles role) => policy.SetDefault(id, ToWindowsRole(role));

    public void Dispose()
    {
        try { Release(enumerator); }
        finally { policy.Dispose(); }
    }

    private static DataFlow Flow(AudioDirection direction) => direction == AudioDirection.Output ? DataFlow.Render : DataFlow.Capture;

    private static Role ToWindowsRole(AudioDeviceRoles role) => role switch
    {
        AudioDeviceRoles.Console => Role.Console,
        AudioDeviceRoles.Multimedia => Role.Multimedia,
        AudioDeviceRoles.Communications => Role.Communications,
        _ => throw new ArgumentOutOfRangeException(nameof(role))
    };
}
