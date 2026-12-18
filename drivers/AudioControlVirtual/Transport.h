#pragma once
#include "Protocol.h"

// For both WDM and Win32. The includer supplies the SDK CTL_CODE definitions.
namespace ac {
constexpr uint32_t DeviceType = 0xAC81;
constexpr uint32_t IoctlQuery = CTL_CODE(DeviceType, Query, METHOD_BUFFERED, FILE_READ_DATA);
constexpr uint32_t IoctlArm = CTL_CODE(DeviceType, Arm, METHOD_BUFFERED, FILE_WRITE_DATA);
constexpr uint32_t IoctlSubmit = CTL_CODE(DeviceType, Submit, METHOD_BUFFERED, FILE_WRITE_DATA);
constexpr uint32_t IoctlRevoke = CTL_CODE(DeviceType, Revoke, METHOD_BUFFERED, FILE_WRITE_DATA);
constexpr uint32_t IoctlRefresh = CTL_CODE(DeviceType, RefreshRoute, METHOD_BUFFERED, FILE_WRITE_DATA);
constexpr wchar_t DevicePath[] = L"\\\\.\\Global\\AudioControlVirtualControl";
static_assert(IoctlQuery == 0xAC816000 && IoctlArm == 0xAC81A004 &&
              IoctlSubmit == 0xAC81A008 && IoctlRevoke == 0xAC81A00C && IoctlRefresh == 0xAC81A010);
}
