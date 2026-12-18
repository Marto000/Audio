#include "Driver.h"

static const GUID ControlClass = { 0x7dccc1f7, 0x5902, 0x47f8, {0xa8,0x71,0x65,0xf2,0xd1,0x0e,0x9e,0x24} };
static UNICODE_STRING DeviceName = RTL_CONSTANT_STRING(L"\\Device\\AudioControlVirtualControl");
static UNICODE_STRING LinkName = RTL_CONSTANT_STRING(L"\\DosDevices\\Global\\AudioControlVirtualControl");
static PDEVICE_OBJECT ControlDevice;
static PFILE_OBJECT OwnerFile;
static PEPROCESS OwnerProcess;
static PACCESS_TOKEN OwnerToken;
static uint64_t Instance;
static const struct {
    UCHAR revision, count;
    SID_IDENTIFIER_AUTHORITY authority;
    ULONG sub[6];
} BrokerSid = { SID_REVISION, 6, SECURITY_NT_AUTHORITY,
    { SECURITY_SERVICE_ID_BASE_RID, 4190362778u, 1606171268u, 808478466u, 3026236061u, 2705364386u } };

static SECURITY_DESCRIPTOR BrokerSecurity;
alignas(ULONG) static UCHAR BrokerAcl[sizeof(ACL) + sizeof(ACCESS_ALLOWED_ACE) - sizeof(ULONG) + sizeof(BrokerSid)];

static NTSTATUS BuildBrokerSecurity() {
    auto acl = reinterpret_cast<PACL>(BrokerAcl);
    auto sid = const_cast<void*>(static_cast<const void*>(&BrokerSid));
    NTSTATUS status = RtlCreateSecurityDescriptor(&BrokerSecurity, SECURITY_DESCRIPTOR_REVISION);
    if (NT_SUCCESS(status)) status = RtlCreateAcl(acl, sizeof(BrokerAcl), ACL_REVISION);
    if (NT_SUCCESS(status)) status = RtlAddAccessAllowedAce(acl, ACL_REVISION,
        FILE_GENERIC_READ | FILE_GENERIC_WRITE, sid);
    if (NT_SUCCESS(status)) status = RtlSetDaclSecurityDescriptor(&BrokerSecurity, TRUE, acl, FALSE);
    if (NT_SUCCESS(status)) status = RtlSetOwnerSecurityDescriptor(&BrokerSecurity, SeExports->SeLocalSystemSid, FALSE);
    if (NT_SUCCESS(status)) status = RtlSetGroupSecurityDescriptor(&BrokerSecurity, SeExports->SeLocalSystemSid, FALSE);
    return status;
}
static bool CheckBrokerAccess(PACCESS_TOKEN token) {
    SECURITY_SUBJECT_CONTEXT context{};
    SeCaptureSubjectContext(&context);
    PPRIVILEGE_SET privileges = nullptr;
    GENERIC_MAPPING mapping = { FILE_GENERIC_READ, FILE_GENERIC_WRITE, FILE_GENERIC_EXECUTE, FILE_ALL_ACCESS };
    ACCESS_MASK granted = 0;
    NTSTATUS accessStatus;
    bool valid = SeQuerySubjectContextToken(&context) == token &&
        SeAccessCheck(&BrokerSecurity, &context, FALSE, FILE_READ_DATA | FILE_WRITE_DATA, 0,
            &privileges, &mapping, UserMode, &granted, &accessStatus);
    if (privileges) SeFreePrivileges(privileges);
    SeReleaseSubjectContext(&context);
    return valid;
}
// Fail closed for impersonation, kernel requests, foreign sessions and borrowed handles.
static PACCESS_TOKEN Authenticate(PIRP irp) {
    if (KeGetCurrentIrql() != PASSIVE_LEVEL || irp->RequestorMode != UserMode ||
        IoGetRequestorProcess(irp) != PsGetCurrentProcess()) return nullptr;
    BOOLEAN copy, effective;
    SECURITY_IMPERSONATION_LEVEL level;
    auto impersonation = PsReferenceImpersonationToken(PsGetCurrentThread(), &copy, &effective, &level);
    if (impersonation) {
        PsDereferenceImpersonationToken(impersonation);
        return nullptr;
    }
    auto token = PsReferencePrimaryToken(PsGetCurrentProcess());
    ULONG session = MAXULONG;
    PTOKEN_USER user = nullptr;
    bool valid = NT_SUCCESS(IoGetRequestorSessionId(irp, &session)) && session == 0 &&
        NT_SUCCESS(SeQueryInformationToken(token, TokenUser, reinterpret_cast<PVOID*>(&user))) &&
        RtlEqualSid(user->User.Sid, SeExports->SeLocalServiceSid) &&
        SeTokenIsRestricted(token) &&
        CheckBrokerAccess(token);
    if (user) ExFreePool(user);
    if (!valid) { PsDereferencePrimaryToken(token); return nullptr; }
    return token;
}

NTSTATUS CreateControl(PDRIVER_OBJECT driver) {
    // Publish only after replacing the closed initial DACL with the exact service SID.
    NTSTATUS status = BuildBrokerSecurity();
    if (!NT_SUCCESS(status)) return status;
    UNICODE_STRING acl = RTL_CONSTANT_STRING(L"D:P(A;;GA;;;SY)");
    status = IoCreateDeviceSecure(driver, 0, &DeviceName, ac::DeviceType,
        FILE_DEVICE_SECURE_OPEN, FALSE, &acl, &ControlClass, &ControlDevice);
    if (!NT_SUCCESS(status)) return status;
    HANDLE handle = nullptr;
    status = ObOpenObjectByPointer(ControlDevice, OBJ_KERNEL_HANDLE, nullptr, WRITE_DAC,
        nullptr, KernelMode, &handle);
    if (NT_SUCCESS(status)) {
        status = ZwSetSecurityObject(handle, DACL_SECURITY_INFORMATION | PROTECTED_DACL_SECURITY_INFORMATION,
            &BrokerSecurity);
        ZwClose(handle);
    }
    if (!NT_SUCCESS(status)) { IoDeleteDevice(ControlDevice); ControlDevice = nullptr; return status; }
    status = IoCreateSymbolicLink(&LinkName, &DeviceName);
    if (!NT_SUCCESS(status)) { IoDeleteDevice(ControlDevice); ControlDevice = nullptr; return status; }
    Instance = Now();
    return STATUS_SUCCESS;
}
void EnableControl() { ControlDevice->Flags &= ~DO_DEVICE_INITIALIZING; }
bool IsControl(PDEVICE_OBJECT device) { return device->DeviceType == ac::DeviceType; }
void DeleteControl() {
    if (ControlDevice) {
        IoDeleteSymbolicLink(&LinkName);
        IoDeleteDevice(ControlDevice);
        ControlDevice = nullptr;
    }
}
static NTSTATUS MapResult(ac::Result result) {
    switch (result) {
    case ac::Ok: return STATUS_SUCCESS;
    case ac::InvalidMessage: return STATUS_INVALID_PARAMETER;
    case ac::Expired: return STATUS_IO_TIMEOUT;
    case ac::Full: return STATUS_BUFFER_OVERFLOW;
    case ac::Cancelled: return STATUS_CANCELLED;
    default: return STATUS_INVALID_DEVICE_STATE;
    }
}
static bool GetOperation(ULONG code, ac::Operation& op) {
    switch (code) {
    case ac::IoctlQuery: op = ac::Query; return true;
    case ac::IoctlArm: op = ac::Arm; return true;
    case ac::IoctlSubmit: op = ac::Submit; return true;
    case ac::IoctlRevoke: op = ac::Revoke; return true;
    case ac::IoctlRefresh: op = ac::RefreshRoute; return true;
    default: return false;
    }
}
NTSTATUS DispatchControl(PDEVICE_OBJECT, PIRP irp) {
    auto stack = IoGetCurrentIrpStackLocation(irp);
    auto file = stack->FileObject;
    NTSTATUS status = STATUS_INVALID_DEVICE_REQUEST;
    ULONG_PTR information = 0;
    KIRQL irql;
    if (stack->MajorFunction == IRP_MJ_CLEANUP || stack->MajorFunction == IRP_MJ_CLOSE) {
        PEPROCESS process = nullptr;
        PACCESS_TOKEN token = nullptr;
        KeAcquireSpinLock(&Gate, &irql);
        if (OwnerFile && OwnerFile == file) {
            Ring.Close();
            OwnerFile = nullptr;
            process = OwnerProcess;
            token = OwnerToken;
            OwnerProcess = nullptr;
            OwnerToken = nullptr;
        }
        KeReleaseSpinLock(&Gate, irql);
        if (token) PsDereferencePrimaryToken(token);
        if (process) ObDereferenceObject(process);
        status = STATUS_SUCCESS;
    } else if (stack->MajorFunction == IRP_MJ_CREATE || stack->MajorFunction == IRP_MJ_DEVICE_CONTROL) {
        auto token = Authenticate(irp);
        status = STATUS_ACCESS_DENIED;
        if (token && file) {
            auto process = PsGetCurrentProcess();
            if (stack->MajorFunction == IRP_MJ_CREATE) {
                auto security = stack->Parameters.Create.SecurityContext;
                ACCESS_MASK access = security ? security->DesiredAccess : 0;
                GENERIC_MAPPING mapping = { FILE_GENERIC_READ, FILE_GENERIC_WRITE, FILE_GENERIC_EXECUTE, FILE_ALL_ACCESS };
                RtlMapGenericMask(&access, &mapping);
                if (!file->FileName.Length && !file->RelatedFileObject &&
                    (access & (FILE_READ_DATA | FILE_WRITE_DATA)) == (FILE_READ_DATA | FILE_WRITE_DATA)) {
                    ObReferenceObject(process);
                    KeAcquireSpinLock(&Gate, &irql);
                    if (ReadAcquire8(reinterpret_cast<volatile CHAR*>(&irp->Cancel))) status = STATUS_CANCELLED;
                    else if (Started && Powered && !Quiescing && !OwnerFile) {
                        OwnerFile = file; OwnerProcess = process; OwnerToken = token;
                        Ring.Open();
                        status = STATUS_SUCCESS;
                    } else status = STATUS_DEVICE_BUSY;
                    KeReleaseSpinLock(&Gate, irql);
                    if (NT_SUCCESS(status)) token = nullptr; // Ownership transferred.
                    else ObDereferenceObject(process);
                }
            } else {
                const auto& request = stack->Parameters.DeviceIoControl;
                auto bytes = static_cast<uint8_t*>(irp->AssociatedIrp.SystemBuffer);
                ac::Operation op{};
                KeAcquireSpinLock(&Gate, &irql);
                if (OwnerFile == file && OwnerProcess == process && OwnerToken != token) {
                    Ring.Invalidate();
                } else if (OwnerFile == file && OwnerProcess == process && OwnerToken == token) {
                    if (!Started || !Powered || Quiescing) status = STATUS_DEVICE_NOT_READY;
                    else if (!GetOperation(request.IoControlCode, op) || !bytes ||
                        request.OutputBufferLength != ac::StatusBytes) {
                        Ring.Invalidate();
                        status = STATUS_INVALID_PARAMETER;
                    } else {
                        // METHOD_BUFFERED shares input and output storage. Decode/copy before overwriting.
                        const auto now = Now();
                        status = MapResult(Ring.Exchange(op, bytes, request.InputBufferLength, now, ReadAcquire8(reinterpret_cast<volatile CHAR*>(&irp->Cancel)) != FALSE));
                        if (ReadAcquire8(reinterpret_cast<volatile CHAR*>(&irp->Cancel))) {
                            Ring.Invalidate();
                            status = STATUS_CANCELLED;
                        }
                        if (NT_SUCCESS(status)) {
                            Ring.Status(bytes, Instance, CapturePosition, now);
                            information = ac::StatusBytes;
                        } else RtlZeroMemory(bytes, ac::StatusBytes);
                    }
                }
                KeReleaseSpinLock(&Gate, irql);
            }
        }
        if (!token && status == STATUS_ACCESS_DENIED && stack->MajorFunction == IRP_MJ_DEVICE_CONTROL &&
            file && IoGetRequestorProcess(irp) == PsGetCurrentProcess()) {
            KeAcquireSpinLock(&Gate, &irql);
            if (OwnerFile == file && OwnerProcess == PsGetCurrentProcess()) Ring.Invalidate();
            KeReleaseSpinLock(&Gate, irql);
        }
        if (token) PsDereferencePrimaryToken(token);
    }
    irp->IoStatus.Status = status;
    irp->IoStatus.Information = information;
    IoCompleteRequest(irp, IO_NO_INCREMENT);
    return status;
}
