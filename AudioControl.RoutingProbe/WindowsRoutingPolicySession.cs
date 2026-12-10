using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32;
using AudioControl.Core;

namespace AudioControl.RoutingProbe;

internal sealed class WindowsRoutingPolicySession : IRoutingWriter
{
    private const int NoInterface = unchecked((int)0x80004002);
    private const int ClassNotRegistered = unchecked((int)0x80040154);
    private const int ClassNotAvailable = unchecked((int)0x80040111);
    private const int NotImplemented = unchecked((int)0x80004001);

    private const string ClassName = "Windows.Media.Internal.AudioPolicyConfig";
    private const int GetPersistedEndpointSlot = 26;
    private const int SetPersistedEndpointSlot = 25;
    private static readonly Guid Modern = new("AB3D4648-E242-459F-B02F-541C70306324");
    private static readonly Guid Downlevel = new("2A59116D-6C4F-45E0-A74F-707E3FEF9258");

    private nint factory;
    private bool initialized;
    private GetPersistedEndpoint? read;
    private SetPersistedEndpoint? write;
    public bool CanWrite => write is not null;

    public ProbeCapability Capability { get; private set; }
    public int InitializationResult { get; private set; }
    public IReadOnlyList<ActivationAttempt> Activations { get; private set; } = [];

    public static bool IsQueryBuild(int build, int? updateRevision, Architecture architecture) =>
        build == 26300 && updateRevision == 10248 && architecture == Architecture.X64;

    public static int? ReadUpdateRevision()
    {
        if (!OperatingSystem.IsWindows())
            return null;

        try
        {
            return Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "UBR", null) as int?;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SecurityException)
        {
            return null;
        }
    }

    public static WindowsRoutingPolicySession Open(bool requestQuery, int? updateRevision, bool requestWrite = false)
    {
        var session = new WindowsRoutingPolicySession();
        try
        {
            session.Initialize(requestQuery, updateRevision, requestWrite);
            return session;
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    private void Initialize(bool requestQuery, int? updateRevision, bool requestWrite)
    {
        if (!OperatingSystem.IsWindows() || RuntimeInformation.OSArchitecture != Architecture.X64 ||
            RuntimeInformation.ProcessArchitecture != Architecture.X64)
        {
            InitializationResult = NotImplemented;
            Capability = ProbeCapability.Unavailable;
            return;
        }

        InitializationResult = RoInitialize(1); // RO_INIT_MULTITHREADED
        if (InitializationResult < 0)
        {
            Capability = ProbeCapability.ActivationError;
            return;
        }

        initialized = true;
        var createResult = WindowsCreateString(ClassName, (uint)ClassName.Length, out var runtimeClass);
        if (createResult < 0)
        {
            InitializationResult = createResult;
            Capability = ProbeCapability.ActivationError;
            return;
        }

        try
        {
            var modernResult = Activate(runtimeClass, Modern, out factory);
            var downlevelResult = Activate(runtimeClass, Downlevel, out var legacy);
            var hasLegacy = legacy != 0;
            if (hasLegacy)
                Marshal.Release(legacy);

            Activations = [new(FactoryVariant.Modern, modernResult), new(FactoryVariant.Downlevel, downlevelResult)];
            if (factory == 0)
            {
                Capability = hasLegacy ? ProbeCapability.DetectionOnly :
                    IsAbsent(modernResult) && IsAbsent(downlevelResult)
                        ? ProbeCapability.Unavailable : ProbeCapability.ActivationError;
                return;
            }

            Capability = ProbeCapability.DetectionOnly;
            if (!requestQuery || !IsQueryBuild(Environment.OSVersion.Version.Build, updateRevision, RuntimeInformation.ProcessArchitecture))
                return;

            var table = Marshal.ReadIntPtr(factory);
            var getter = Marshal.ReadIntPtr(table, GetPersistedEndpointSlot * IntPtr.Size);
            if (getter == 0)
                return;

            read = Marshal.GetDelegateForFunctionPointer<GetPersistedEndpoint>(getter);
            Capability = ProbeCapability.Available;
            if (requestWrite)
            {
                var setter = Marshal.ReadIntPtr(table, SetPersistedEndpointSlot * IntPtr.Size);
                if (setter != 0)
                    write = Marshal.GetDelegateForFunctionPointer<SetPersistedEndpoint>(setter);
            }
        }
        finally { _ = WindowsDeleteString(runtimeClass); }
    }

    public NativePolicyRead Read(uint pid, RoutingRole role)
    {
        ObjectDisposedException.ThrowIf(!initialized, this);
        if (read is null)
            throw new InvalidOperationException("The private getter is disabled.");

        var id = nint.Zero;
        try
        {
            var result = read(factory, pid, 0, (int)role, out id);
            if (result != 0 || id == 0)
                return new(result, null);

            var buffer = WindowsGetStringRawBuffer(id, out var length);
            return length == 0 ? new(result, "") :
                new(result, Marshal.PtrToStringUni(buffer, checked((int)length)));
        }
        finally
        {
            if (id != 0)
                _ = WindowsDeleteString(id);
        }
    }

    public int Write(uint pid, ApplicationOutputRole role, string? endpointId)
    {
        if (write is null || role is not (ApplicationOutputRole.Console or ApplicationOutputRole.Multimedia) ||
            endpointId is not null && !RoutingPolicyProbe.IsRecognizedRenderEndpoint(endpointId))
            return NotImplemented;

        // A null HSTRING clears this application's preference for the requested role.
        if (endpointId is null)
            return write(factory, pid, 0, (int)role, 0);

        var deviceInterface = RoutingPolicyProbe.DeviceInterfacePrefix + endpointId + RoutingPolicyProbe.RenderInterfaceSuffix;
        var result = WindowsCreateString(deviceInterface, (uint)deviceInterface.Length, out var value);
        if (result < 0)
            return result;
        try { return write(factory, pid, 0, (int)role, value); }
        finally { _ = WindowsDeleteString(value); }
    }

    public void Dispose()
    {
        read = null;
        write = null;
        try
        {
            if (factory != 0)
            {
                Marshal.Release(factory);
                factory = 0;
            }
        }
        finally
        {
            if (initialized)
            {
                initialized = false;
                RoUninitialize();
            }
        }
    }

    private static int Activate(nint className, Guid iid, out nint instance)
    {
        var result = RoGetActivationFactory(className, in iid, out instance);
        if (result < 0)
        {
            instance = 0;
            return result;
        }
        return instance != 0 ? result : unchecked((int)0x80004003); // E_POINTER
    }

    private static bool IsAbsent(int result) => result is NoInterface or ClassNotRegistered or ClassNotAvailable;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int GetPersistedEndpoint(nint instance, uint pid, int flow, int role, out nint endpoint);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int SetPersistedEndpoint(nint instance, uint pid, int flow, int role, nint endpoint);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int RoInitialize(uint mode);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern void RoUninitialize();

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int RoGetActivationFactory(nint className, in Guid iid, out nint factory);

    [DllImport("combase.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string source, uint length, out nint value);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern nint WindowsGetStringRawBuffer(nint value, out uint length);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int WindowsDeleteString(nint value);
}
