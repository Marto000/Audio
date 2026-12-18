#pragma once
#include <Windows.h>
#include <winioctl.h>
#include "Transport.h"

// Synchronous user-side transport for the future restricted AudioControlVirtualBroker.
// No service setup, endpoint access, DSP, automatic ARM or audio device activation.
namespace ac {
class BrokerTransport final {
    HANDLE handle = INVALID_HANDLE_VALUE;
public:
    BrokerTransport() = default;
    ~BrokerTransport() { Close(); }
    BrokerTransport(const BrokerTransport&) = delete;
    BrokerTransport& operator=(const BrokerTransport&) = delete;

    bool Open() {
        if (handle != INVALID_HANDLE_VALUE) return false;
        handle = CreateFileW(DevicePath, GENERIC_READ | GENERIC_WRITE, 0,
            nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
        return handle != INVALID_HANDLE_VALUE;
    }
    void Close() {
        if (handle != INVALID_HANDLE_VALUE) {
            CloseHandle(handle);
            handle = INVALID_HANDLE_VALUE;
        }
    }
    static uint64_t Clock() {
        ULONGLONG time;
        QueryInterruptTimePrecise(&time);
        return time;
    }
    // Serialized on the broker's owning worker. On any failure the opening is consumed.
    bool Call(Operation op, const uint8_t* input, uint32_t length, uint8_t (&output)[StatusBytes]) {
        memset(output, 0, sizeof(output));
        Message message{};
        if (handle == INVALID_HANDLE_VALUE || !Decode(op, input, length, message)) {
            Close();
            return false;
        }
        const DWORD code = op == Query ? IoctlQuery :
            CTL_CODE(DeviceType, op, METHOD_BUFFERED, FILE_WRITE_DATA);
        DWORD transferred = 0;
        if (!DeviceIoControl(handle, code, const_cast<uint8_t*>(input), length,
            output, sizeof(output), &transferred, nullptr) ||
            transferred != sizeof(output) || Read(output, 2) != Version ||
            Read(output+2, 2) != StatusBytes || Read(output+4, 4) > 3) {
            memset(output, 0, sizeof(output));
            Close();
            return false;
        }
        return true;
    }
};
}
