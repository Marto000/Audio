#define AC_TEST_CAPTURE
#include "BrokerTransport.h"
#include <algorithm>
#include <array>
#include <cstdio>
#include <cstdlib>
#include <mutex>
#include <random>
#include <thread>

using namespace ac;
static unsigned checks;
#define CHECK(test) do { ++checks; if (!(test)) { std::fprintf(stderr, "line %d: %s\n", __LINE__, #test); std::abort(); } } while (false)

struct Wire {
    std::array<uint8_t, MaxBytes + 1> bytes{};
    uint32_t size = HeaderBytes;
    Wire(uint64_t generation = 0, uint64_t sequence = 0, uint64_t admission = 0,
         uint64_t deadline = 0, uint32_t frames = 0, bool silence = false) {
        Write(bytes.data(), 2, Version); Write(bytes.data()+2, 2, HeaderBytes);
        Write(bytes.data()+4, 4, silence ? 1 : 0);
        Write(bytes.data()+8, 8, generation); Write(bytes.data()+16, 8, sequence);
        Write(bytes.data()+24, 8, admission); Write(bytes.data()+32, 8, deadline);
        Write(bytes.data()+40, 4, frames); Write(bytes.data()+44, 4, silence ? 0 : frames*2);
        if (!silence) {
            size += frames*2;
            if (size <= MaxBytes) std::fill(bytes.begin()+HeaderBytes, bytes.begin()+size, uint8_t(0x5a));
        }
    }
    Result Call(Ring& ring, Operation op, uint64_t now, bool cancel = false) const {
        return ring.Exchange(op, bytes.data(), size, now, cancel);
    }
};
static bool Zero(const uint8_t* bytes, size_t count) {
    return std::all_of(bytes, bytes+count, [](uint8_t b) { return b == 0; });
}
static void Start(Ring& ring, uint64_t now) {
    ring.SetRunning(true); ring.Open();
    CHECK(Wire().Call(ring, Arm, now) == Ok);
}
static Wire Block(const Ring& ring, uint64_t now, unsigned frames = Frames, bool silent = false) {
    return Wire(ring.handleGeneration, ring.sequence+1, now, now+MaxAge, frames, silent);
}

static void ProtocolVectors() {
    // Fixed D2 managed vector (VirtualDriverProtocolTests.HeaderMatchesFixedLittleEndianVector).
    const uint8_t vector[] = {
        1,0,48,0,0,0,0,0,1,2,3,4,5,6,7,8,17,18,19,20,21,22,23,24,
        33,34,35,36,37,38,39,40,65,34,35,36,37,38,39,40,2,0,0,0,4,0,0,0,1,128,255,127
    };
    Message message{};
    CHECK(Decode(Submit, vector, sizeof(vector), message));
    CHECK(message.generation == 0x0807060504030201ull && message.sequence == 0x1817161514131211ull);
    CHECK(message.admission == 0x2827262524232221ull && message.deadline == 0x2827262524232241ull);
    CHECK(message.frames == 2 && message.payload == 4 && message.flags == 0);
    for (unsigned frames : {1u, Frames}) for (bool silent : {false,true}) {
        Wire wire(7, 1, 1, 1+MaxAge, frames, silent);
        CHECK(Decode(Submit, wire.bytes.data(), wire.size, message));
        CHECK(!Decode(Submit, wire.bytes.data(), wire.size-1, message));
        CHECK(!Decode(Submit, wire.bytes.data(), wire.size+1, message));
        for (uint32_t length = 0; length < wire.size; ++length)
            CHECK(!Decode(Submit, wire.bytes.data(), length, message));
    }
    for (auto op : {Query, Arm, Revoke, RefreshRoute, Submit, static_cast<Operation>(0x805)}) {
        Wire wire;
        CHECK(Decode(op, wire.bytes.data(), wire.size, message) == (op == Query || op == Arm));
    }
    Wire renew(42);
    CHECK(Decode(RefreshRoute, renew.bytes.data(), renew.size, message));
    CHECK(Decode(Revoke, renew.bytes.data(), renew.size, message));
    for (unsigned i = 4; i < HeaderBytes; ++i) {
        Wire wire;
        wire.bytes[i] = 1;
        CHECK(!Decode(Query, wire.bytes.data(), wire.size, message));
    }
    for (auto field : {0u,2u,4u,8u,16u,24u,32u,40u,44u}) {
        Wire wire(1,1,10,100,1);
        unsigned size = field < 4 ? 2 : field == 4 || field >= 40 ? 4 : 8;
        Write(wire.bytes.data()+field, size, field == 8 || field == 16 ? 0 : UINT64_MAX);
        CHECK(!Decode(Submit, wire.bytes.data(), wire.size, message));
    }
    std::mt19937 random(842);
    for (unsigned i = 0; i < 10000; ++i) {
        Wire wire;
        for (auto& byte : wire.bytes) byte = uint8_t(random());
        wire.bytes[0] = 255;
        uint32_t size = random() % uint32_t(wire.bytes.size()+1);
        CHECK(!Decode(static_cast<Operation>(0x800+i%6), wire.bytes.data(), size, message));
    }
    CHECK(!Decode(Submit, nullptr, MaxBytes, message));
    BrokerTransport client;
    uint8_t output[StatusBytes];
    CHECK(!client.Call(Query, renew.bytes.data(), renew.size, output)); // No device I/O.
    CHECK(Zero(output, sizeof(output)));
}

static void Lifecycle() {
    Ring ring{};
    uint8_t output[PacketBytes];
    uint64_t now = Period;
    CHECK(Wire().Call(ring, Arm, now) == InvalidState);
    for (unsigned i = 0; i < 1000; ++i) {
        now += 10*Period;
        Start(ring, now);
        CHECK(Block(ring,now).Call(ring,Submit,now) == Ok);
        CHECK(Block(ring,now).Call(ring,Submit,now,true) == Cancelled);
        CHECK(ring.queued == 0 && !ring.armed && Zero(reinterpret_cast<uint8_t*>(ring.slots),sizeof(ring.slots)));
        ring.Capture(output,now+Period,0);
        CHECK(Zero(output,sizeof(output)));
        CHECK(Wire().Call(ring,Arm,now+Period) == InvalidState);
        ring.Close(); ring.SetRunning(false);
    }
    CHECK(ring.accepted == 1000ull*Frames && ring.dropped == ring.accepted && !ring.published);
}
static void BoundsAndExpiry() {
    Ring ring{};
    uint64_t now = 10*Period;
    Start(ring,now);
    CHECK(Block(ring,now,1).Call(ring,Submit,now) == Ok);
    CHECK(Block(ring,now,Frames).Call(ring,Submit,now) == Ok);
    uint8_t reply[StatusBytes], output[PacketBytes];
    ring.Status(reply,77,0,now);
    CHECK(Read(reply,2)==1 && Read(reply+2,2)==112 && Read(reply+4,4)==3);
    CHECK(Read(reply+8,8)==77 && Read(reply+24,4)==0 && Read(reply+28,4)==481);
    ring.Capture(output,now+Period,0);
    CHECK(std::all_of(output,output+sizeof(output),[](uint8_t x){return x==0x5a;}));
    ring.Status(reply,77,Frames,now+Period);
    CHECK(Read(reply+24,4)==480 && Read(reply+28,4)==1 && Read(reply+56,8)==480);
    ring.Capture(output,now+2*Period,0);
    CHECK(output[0]==0x5a && output[1]==0x5a && Zero(output+2,sizeof(output)-2));
    CHECK(ring.published==481 && ring.deficit==479);
    CHECK(Wire(ring.handleGeneration).Call(ring,Revoke,now+2*Period)==Ok);
    CHECK(Wire(ring.handleGeneration).Call(ring,Revoke,now+2*Period)==Ok);
    ring.Close();
    for (unsigned scenario = 0; scenario < 8; ++scenario) {
        now += 100*Period;
        Start(ring,now);
        CHECK(Block(ring,now).Call(ring,Submit,now)==Ok);
        switch (scenario) {
        case 0:
            CHECK(Block(ring,now).Call(ring,Submit,now)==Ok);
            CHECK(Block(ring,now).Call(ring,Submit,now)==Full);
            break;
        case 1: CHECK(Wire(ring.handleGeneration,1,now,now+MaxAge,1).Call(ring,Submit,now)==InvalidMessage); break;
        case 2: CHECK(Wire(ring.handleGeneration+1,2,now,now+MaxAge,1).Call(ring,Submit,now)==InvalidMessage); break;
        case 3: CHECK(Wire(ring.handleGeneration,2,now+1,now+MaxAge,1).Call(ring,Submit,now)==InvalidMessage); break;
        case 4: ring.Observe(now+ProducerLease); break;
        case 5: ring.SetRunning(false); break;
        case 6: ring.Close(); break;
        case 7: ring.Capture(output,now+Period,2); CHECK(Zero(output,sizeof(output))); break;
        }
        ring.Capture(output,now+ProducerLease+Period,0);
        CHECK(Zero(output,sizeof(output)) && !ring.queued && !ring.armed);
        ring.Close();
    }
    now += 100*Period; Start(ring,now);
    CHECK(Wire(ring.handleGeneration,1,now-9*Period,now+Period,Frames).Call(ring,Submit,now)==Ok);
    ring.Capture(output,now+Period,0);
    CHECK(Zero(output,sizeof(output)) && !ring.armed);
    ring.Close();
    now += 100*Period; Start(ring,now);
    for (unsigned i=0;i<60;++i) {
        CHECK(Block(ring,now,Frames,true).Call(ring,Submit,now)==Ok);
        if (i%25==0) CHECK(Wire(ring.handleGeneration).Call(ring,RefreshRoute,now)==Ok);
        now += Period;
        ring.Capture(output,now,0);
        CHECK(Zero(output,sizeof(output)) && ring.armed);
    }
    ring.Observe(now-1);
    ring.Close(); ring.Open();
    CHECK(Wire().Call(ring,Arm,now)==InvalidState && ring.clockFault);
}
static void ConcurrentRevocation() {
    uint8_t output[PacketBytes];
    for (unsigned i=0;i<300;++i) {
        Ring ring{};
        std::mutex gate;
        const uint64_t now=Period;
        Start(ring,now);
        auto wire=Block(ring,now);
        Result first=InvalidState, second=InvalidState;
        std::thread a([&]{std::lock_guard lock(gate);first=wire.Call(ring,Submit,now);});
        std::thread b([&]{std::lock_guard lock(gate);second=wire.Call(ring,Submit,now);});
        a.join(); b.join();
        CHECK((first==Ok && second==InvalidMessage)||(second==Ok && first==InvalidMessage));
        ring.Capture(output,now+Period,0);
        CHECK(Zero(output,sizeof(output)) && ring.accepted==Frames && ring.dropped==Frames);
        ring.Close(); Start(ring,now+Period);
        CHECK(Block(ring,now+Period).Call(ring,Submit,now+Period)==Ok);
        std::thread reader([&]{std::lock_guard lock(gate);ring.Capture(output,now+2*Period,0);});
        std::thread revoke([&]{std::lock_guard lock(gate);ring.Invalidate();});
        reader.join(); revoke.join();
        CHECK(Zero(output,sizeof(output)) || std::all_of(output,output+sizeof(output),[](uint8_t x){return x==0x5a;}));
        ring.Capture(output,now+3*Period,0);
        CHECK(Zero(output,sizeof(output)) && !ring.queued);
    }
}
static std::array<uint8_t,4098> mapping;
static uint64_t completedPackets, readPackets;
void ac::RevokeCaptureLocked() {
    ScrubCapture(mapping.data()+1,4096,completedPackets,readPackets);
}
static void PendingCapture() {
    constexpr uint64_t now=10*Period;
    for (unsigned scenario=0; scenario<7; ++scenario) {
        Ring ring{};
        Start(ring,now);
        mapping.fill(0xcc);
        completedPackets=uint64_t(UINT32_MAX)+1;
        readPackets=completedPackets-1;
        CHECK(Block(ring,now).Call(ring,Submit,now)==Ok);
        ring.Capture(mapping.data()+1,now+Period,0);
        CHECK(mapping[1]==0x5a);
        CHECK(Block(ring,now+Period).Call(ring,Submit,now+Period)==Ok);
        switch (scenario) {
        case 0: CHECK(Wire(ring.handleGeneration).Call(ring,Revoke,now+Period)==Ok); break;
        case 1: ring.Close(); break;
        case 2: ring.SetRunning(false); break;
        case 3: ring.Observe(now+Period+ProducerLease); break;
        case 4: CHECK(Wire().Call(ring,Query,now+Period,true)==Cancelled); break;
        case 5: CHECK(Wire().Call(ring,Submit,now+Period)==InvalidMessage); break;
        case 6: {
            std::mutex gate;
            std::thread tick([&]{std::lock_guard lock(gate);ring.Capture(mapping.data()+1,now+2*Period,0);});
            std::thread cancel([&]{std::lock_guard lock(gate);ring.Close();});
            tick.join();cancel.join();break;
        }
        }
        CHECK(!ring.armed && !ring.queued && readPackets==completedPackets);
        CHECK(Zero(mapping.data()+1,4096) && mapping.front()==0xcc && mapping.back()==0xcc);
    }
}
static void VirtualHour() {
    Ring ring{};
    uint8_t packet[PacketBytes];
    uint64_t now=Period;
    Start(ring,now);
    constexpr unsigned periods=360000;
    for(unsigned i=0;i<periods;++i){
        if(i%25==0)CHECK(Wire(ring.handleGeneration).Call(ring,RefreshRoute,now)==Ok);
        auto frames=i%2==0?Frames:1u;
        bool silent=i%3==0;
        CHECK(Block(ring,now,frames,silent).Call(ring,Submit,now)==Ok);
        now+=Period;
        memset(packet,0xcc,sizeof(packet));
        ring.Capture(packet,now,0);
        CHECK(ring.armed&&ring.queued==0);
        if(silent)CHECK(Zero(packet,sizeof(packet)));
        else CHECK(packet[0]==0x5a&&Zero(packet+frames*2,sizeof(packet)-frames*2));
    }
    CHECK(ring.accepted==ring.published&&ring.dropped==0&&ring.deficit==uint64_t(periods/2)*(Frames-1));
    ring.Close();
    std::printf("Virtual endurance: 3600 s, %llu accepted/published, 0 drops.\n",
        static_cast<unsigned long long>(ring.published));
}
int main() {
    VirtualHour();
    PendingCapture();
    ProtocolVectors(); Lifecycle(); BoundsAndExpiry(); ConcurrentRevocation();
    std::printf("PASS: %u assertions, 10000 malformed messages, 1000 lifecycles, 300 concurrent races; Ring=%zu B.\n",
        checks,sizeof(Ring));
}
