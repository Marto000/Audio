#pragma once
#include "../Protocol.h"

namespace ac {
constexpr uint32_t PipeHeader = 4;
constexpr uint32_t PipeRequestBytes = PipeHeader + MaxBytes;
constexpr uint32_t PipeReplyBytes = PipeHeader + StatusBytes;
constexpr wchar_t ServiceName[] = L"AudioControlVirtualBroker";
constexpr wchar_t PipeName[] = L"\\\\.\\pipe\\AudioControl.VirtualBroker.v2";
constexpr uint32_t ProofBytes=32, AuthenticatedRequestBytes=PipeRequestBytes+ProofBytes;
constexpr wchar_t ServiceSid[] = L"S-1-5-80-4190362778-1606171268-808478466-3026236061-2705364386";
enum PipeResult : uint32_t { Success, Unauthorized, Malformed, Unavailable, InvalidAttempt };

inline bool ValidStatus(const uint8_t* s) {
    const auto flags=Read(s+4,4), credits=Read(s+24,4), pending=Read(s+28,4);
    const auto now=Read(s+40,8), route=Read(s+96,8), producer=Read(s+104,8);
    return Read(s,2)==Version && Read(s+2,2)==StatusBytes && flags<=3 &&
        Read(s+8,8)!=0 && now && credits%Frames==0 && credits+pending<=2*Frames &&
        ((flags&2) ? ((flags&1) && Read(s+16,8)!=0 && route>now && route-now<=RouteLease &&
            producer>now && producer-now<=ProducerLease && pending>=2-credits/Frames)
            : (!credits && !pending && !route && !producer));
}

// One authenticated pipe connection owns one driver opening and one explicit ARM.
template<class Driver> class BrokerSession {
    Driver& driver;
    bool opened=false, armed=false, consumed=false;
    uint64_t instance=0, generation=0, sequence=0, lastTime=0;
    bool Fail(PipeResult result, uint8_t (&reply)[PipeReplyBytes]) {
        Close();
        memset(reply,0,sizeof(reply));
        Write(reply,4,result);
        return false;
    }
public:
    explicit BrokerSession(Driver& device) : driver(device) {}
    ~BrokerSession() { Close(); }
    void Close() {
        driver.Close();
        opened=armed=false;
        consumed=true;
    }
    bool Exchange(bool authorized, const uint8_t* bytes, uint32_t length,
                  uint8_t (&reply)[PipeReplyBytes]) {
        memset(reply,0,sizeof(reply));
        if (!authorized) return Fail(Unauthorized,reply);
        if (!bytes || length<PipeHeader+HeaderBytes || length>PipeRequestBytes)
            return Fail(Malformed,reply);
        auto op=static_cast<Operation>(Read(bytes,4));
        Message message{};
        if (!Decode(op,bytes+PipeHeader,length-PipeHeader,message))
            return Fail(Malformed,reply);
        if (!opened) {
            if (consumed || op!=Query) return Fail(InvalidAttempt,reply);
            if (!driver.Open()) return Fail(Unavailable,reply);
            opened=true;
        }
        else if (!armed && (consumed || op!=Arm)) return Fail(InvalidAttempt,reply);
        if (op==Arm && (consumed || armed)) return Fail(InvalidAttempt,reply);
        if (op!=Query && op!=Arm && (!armed || message.generation!=generation))
            return Fail(InvalidAttempt,reply);
        if (op==Submit && (sequence==UINT64_MAX || message.sequence!=sequence+1))
            return Fail(InvalidAttempt,reply);
        uint8_t status[StatusBytes]{};
        if (!driver.Call(op,bytes+PipeHeader,length-PipeHeader,status) || !ValidStatus(status))
            return Fail(Unavailable,reply);
        if ((instance && Read(status+8,8)!=instance) || Read(status+40,8)<lastTime)
            return Fail(Unavailable,reply);
        lastTime=Read(status+40,8);
        instance=Read(status+8,8);
        bool driverArmed=(Read(status+4,4)&2)!=0;
        if (op==Arm) {
            if (!driverArmed) return Fail(Unavailable,reply);
            armed=consumed=true;
            generation=Read(status+16,8);
        } else if (op==Revoke) {
            if (driverArmed) return Fail(Unavailable,reply);
            armed=false;
        } else if (driverArmed!=armed || (armed && Read(status+16,8)!=generation))
            return Fail(Unavailable,reply);
        if (op==Submit) sequence=message.sequence;
        memcpy(reply+PipeHeader,status,StatusBytes);
        return true;
    }
};
}
