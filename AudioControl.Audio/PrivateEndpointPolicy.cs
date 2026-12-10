using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using static AudioControl.Audio.CoreAudioInterop;

namespace AudioControl.Audio;

// Private Windows ABI. Expose only the endpoint setter and bind no alternate IID.
internal sealed class PrivateEndpointPolicy : IDisposable
{
    private static readonly Guid ClassId = new("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9");
    private readonly IPolicyConfig policy;

    public PrivateEndpointPolicy()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) ||
            RuntimeInformation.ProcessArchitecture != Architecture.X64)
            throw new NotSupportedException("The private endpoint policy is enabled only on Windows 11 x64.");

        var type = Type.GetTypeFromCLSID(ClassId, throwOnError: true)!;
        var instance = Activator.CreateInstance(type)!;
        try { policy = (IPolicyConfig)instance; }
        catch
        {
            Release(instance);
            throw;
        }
    }

    public void SetDefault(string id, Role role) => Check(policy.SetDefaultEndpoint(id, role));

    public void Dispose() => Release(policy);

    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        // SetDefaultEndpoint is slot 13, including the three IUnknown entries.
        void Reserved01();
        void Reserved02();
        void Reserved03();
        void Reserved04();
        void Reserved05();
        void Reserved06();
        void Reserved07();
        void Reserved08();
        void Reserved09();
        void Reserved10();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string endpointId, Role role);
    }
}
