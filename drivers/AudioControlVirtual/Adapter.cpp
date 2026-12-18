#include "Driver.h"

KSPIN_LOCK Gate;
ac::Ring Ring{};
bool Started = false, Powered = true;
uint64_t CapturePosition = 0;
bool StreamInUse[2]{};
static LONG AdapterClaimed;
bool Quiescing;
static bool PowerRegistered;
static PDRIVER_UNLOAD PortUnload;
static PDRIVER_DISPATCH PortDispatch[IRP_MJ_MAXIMUM_FUNCTION + 1];

void DisableCapture() {
    // Gate held by caller. Keep the existing file identity until cleanup.
    Ring.SetRunning(false);
    Ring.Invalidate();
}

class AdapterPower final : public IAdapterPowerManagement {
    LONG refs = 1;
public:
    NTSTATUS QueryInterface(REFIID id, PVOID* out) override {
        *out = nullptr;
        if (!IsEqualGUIDAligned(id, IID_IUnknown) && !IsEqualGUIDAligned(id, IID_IAdapterPowerManagement))
            return STATUS_NOINTERFACE;
        *out = static_cast<IAdapterPowerManagement*>(this);
        AddRef();
        return STATUS_SUCCESS;
    }
    ULONG AddRef() override { return ULONG(InterlockedIncrement(&refs)); }
    ULONG Release() override {
        LONG remaining = InterlockedDecrement(&refs);
        if (!remaining) { this->~AdapterPower(); ExFreePoolWithTag(this, PoolTag); }
        return ULONG(remaining);
    }
    void PowerChangeState(POWER_STATE power) override {
        KIRQL irql;
        KeAcquireSpinLock(&Gate, &irql);
        Powered = power.DeviceState == PowerDeviceD0;
        if (!Powered) DisableCapture();
        UpdateStreamsLocked(Started && Powered && !Quiescing);
        KeReleaseSpinLock(&Gate, irql);
    }
    NTSTATUS QueryPowerChangeState(POWER_STATE) override { return STATUS_SUCCESS; }
    NTSTATUS QueryDeviceCapabilities(PDEVICE_CAPABILITIES) override { return STATUS_SUCCESS; }
};
static NTSTATUS StartDevice(PDEVICE_OBJECT device, PIRP irp, PRESOURCELIST resources) {
    auto memory = ExAllocatePool2(POOL_FLAG_NON_PAGED, sizeof(AdapterPower), PoolTag);
    if (!memory) return STATUS_INSUFFICIENT_RESOURCES;
    auto power = new(memory) AdapterPower();
    NTSTATUS status = PcRegisterAdapterPowerManagement(power, device);
    power->Release();
    if (!NT_SUCCESS(status)) return status;
    PowerRegistered = true;
    status = InstallEndpoints(device, irp, resources);
    if (!NT_SUCCESS(status)) {
        PcUnregisterAdapterPowerManagement(device);
        PowerRegistered = false;
    }
    KIRQL irql;
    KeAcquireSpinLock(&Gate, &irql);
    Started = NT_SUCCESS(status);
    Quiescing = false;
    Powered = true;
    UpdateStreamsLocked(Started);
    KeReleaseSpinLock(&Gate, irql);
    return status;
}
static DRIVER_ADD_DEVICE AddDevice;
_Use_decl_annotations_
static NTSTATUS AddDevice(PDRIVER_OBJECT driver, PDEVICE_OBJECT pdo) {
    // Single root adapter per driver lifetime. No state may be shared by two FDOs.
    if (InterlockedCompareExchange(&AdapterClaimed, 1, 0) != 0)
        return STATUS_DEVICE_BUSY;
    NTSTATUS status = CreateControl(driver);
    if (NT_SUCCESS(status)) {
        status = PcAddAdapterDevice(driver, pdo, StartDevice, 4, 0);
        if (NT_SUCCESS(status)) EnableControl();
        else DeleteControl();
    }
    if (!NT_SUCCESS(status)) InterlockedExchange(&AdapterClaimed, 0);
    return status;
}
_Dispatch_type_(IRP_MJ_CREATE)
_Dispatch_type_(IRP_MJ_CREATE_NAMED_PIPE)
_Dispatch_type_(IRP_MJ_CLOSE)
_Dispatch_type_(IRP_MJ_READ)
_Dispatch_type_(IRP_MJ_WRITE)
_Dispatch_type_(IRP_MJ_QUERY_INFORMATION)
_Dispatch_type_(IRP_MJ_SET_INFORMATION)
_Dispatch_type_(IRP_MJ_QUERY_EA)
_Dispatch_type_(IRP_MJ_SET_EA)
_Dispatch_type_(IRP_MJ_FLUSH_BUFFERS)
_Dispatch_type_(IRP_MJ_QUERY_VOLUME_INFORMATION)
_Dispatch_type_(IRP_MJ_SET_VOLUME_INFORMATION)
_Dispatch_type_(IRP_MJ_DIRECTORY_CONTROL)
_Dispatch_type_(IRP_MJ_FILE_SYSTEM_CONTROL)
_Dispatch_type_(IRP_MJ_DEVICE_CONTROL)
_Dispatch_type_(IRP_MJ_INTERNAL_DEVICE_CONTROL)
_Dispatch_type_(IRP_MJ_SHUTDOWN)
_Dispatch_type_(IRP_MJ_LOCK_CONTROL)
_Dispatch_type_(IRP_MJ_CLEANUP)
_Dispatch_type_(IRP_MJ_CREATE_MAILSLOT)
_Dispatch_type_(IRP_MJ_QUERY_SECURITY)
_Dispatch_type_(IRP_MJ_SET_SECURITY)
_Dispatch_type_(IRP_MJ_POWER)
_Dispatch_type_(IRP_MJ_SYSTEM_CONTROL)
_Dispatch_type_(IRP_MJ_DEVICE_CHANGE)
_Dispatch_type_(IRP_MJ_QUERY_QUOTA)
_Dispatch_type_(IRP_MJ_SET_QUOTA)
_Dispatch_type_(IRP_MJ_PNP)
static DRIVER_DISPATCH Dispatch;
_Use_decl_annotations_
static NTSTATUS Dispatch(PDEVICE_OBJECT device, PIRP irp) {
    if (IsControl(device)) return DispatchControl(device, irp);
    auto stack = IoGetCurrentIrpStackLocation(irp);
    if (stack->MajorFunction == IRP_MJ_PNP) {
        const auto minor = stack->MinorFunction;
        const bool stop = minor == IRP_MN_STOP_DEVICE || minor == IRP_MN_SURPRISE_REMOVAL || minor == IRP_MN_REMOVE_DEVICE;
        const bool query = minor == IRP_MN_QUERY_STOP_DEVICE || minor == IRP_MN_QUERY_REMOVE_DEVICE;
        const bool cancel = minor == IRP_MN_CANCEL_STOP_DEVICE || minor == IRP_MN_CANCEL_REMOVE_DEVICE;
        if (stop || query || cancel) {
            KIRQL irql;
            KeAcquireSpinLock(&Gate, &irql);
            if (stop) Started = false;
            Quiescing = !cancel;
            if (stop || query) DisableCapture();
            UpdateStreamsLocked(Started && Powered && !Quiescing);
            KeReleaseSpinLock(&Gate, irql);
        }
        if (stop && PowerRegistered) {
            PcUnregisterAdapterPowerManagement(device);
            PowerRegistered = false;
        }
        if (minor == IRP_MN_SURPRISE_REMOVAL || minor == IRP_MN_REMOVE_DEVICE) DeleteControl();
    }
    return PortDispatch[stack->MajorFunction](device, irp);
}
static DRIVER_UNLOAD Unload;
_Use_decl_annotations_
static void Unload(PDRIVER_OBJECT driver) {
    DeleteControl();
    if (PortUnload) PortUnload(driver);
}
extern "C" DRIVER_INITIALIZE DriverEntry;
NTSTATUS DriverEntry(PDRIVER_OBJECT driver, PUNICODE_STRING registry) {
    KeInitializeSpinLock(&Gate);
    NTSTATUS status = PcInitializeAdapterDriver(driver, registry, AddDevice);
    if (!NT_SUCCESS(status)) return status;
    PortUnload = driver->DriverUnload;
    for (ULONG i = 0; i <= IRP_MJ_MAXIMUM_FUNCTION; ++i) {
        PortDispatch[i] = driver->MajorFunction[i];
        driver->MajorFunction[i] = Dispatch;
    }
    driver->DriverUnload = Unload;
    return STATUS_SUCCESS;
}
