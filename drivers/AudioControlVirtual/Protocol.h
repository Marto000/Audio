#pragma once
#ifdef _KERNEL_MODE
using uint8_t = UCHAR;
using uint16_t = USHORT;
using uint32_t = ULONG;
using uint64_t = ULONG64;
#else
#include <stdint.h>
#include <string.h>
#endif

// Wire contract shared by the kernel and the offline native test executable.
// All calls are serialized by the owner; no allocation or Windows dependency.
namespace ac {
constexpr uint16_t Version = 1, HeaderBytes = 48, StatusBytes = 112;
constexpr uint32_t Frames = 480, PacketBytes = Frames * 2, MaxBytes = HeaderBytes + PacketBytes;
constexpr uint64_t Period = 100000, MaxAge = 10 * Period, ProducerLease = 5 * Period, RouteLease = 50 * Period;
enum Operation : uint32_t { Query = 0x800, Arm, Submit, Revoke, RefreshRoute };
enum Result { Ok, InvalidMessage, InvalidState, Expired, Full, Cancelled };
struct Message {
    uint64_t generation, sequence, admission, deadline;
    uint32_t frames, payload, flags;
};

inline uint64_t Read(const uint8_t* bytes, unsigned size) {
    uint64_t value = 0;
    for (unsigned i = 0; i < size; ++i) value |= uint64_t(bytes[i]) << (8 * i);
    return value;
}
inline void Write(uint8_t* bytes, unsigned size, uint64_t value) {
    for (unsigned i = 0; i < size; ++i) bytes[i] = uint8_t(value >> (8 * i));
}
inline bool Decode(Operation op, const uint8_t* bytes, uint32_t length, Message& m) {
    if (!bytes || length < HeaderBytes || length > MaxBytes ||
        Read(bytes, 2) != Version || Read(bytes + 2, 2) != HeaderBytes) return false;
    m = { Read(bytes+8,8), Read(bytes+16,8), Read(bytes+24,8), Read(bytes+32,8),
          uint32_t(Read(bytes+40,4)), uint32_t(Read(bytes+44,4)), uint32_t(Read(bytes+4,4)) };
    if (op == Submit)
        return m.flags <= 1 && m.generation && m.sequence && m.frames && m.frames <= Frames &&
            m.deadline > m.admission && m.deadline - m.admission <= MaxAge &&
            m.payload == (m.flags ? 0u : m.frames * 2) && length == HeaderBytes + m.payload;
    return (op == Query || op == Arm || op == Revoke || op == RefreshRoute) &&
        length == HeaderBytes && !m.flags && !m.sequence && !m.admission && !m.deadline &&
        !m.frames && !m.payload && ((op == Revoke || op == RefreshRoute) ? m.generation != 0 : m.generation == 0);
}

// Caller holds the publication gate and owns the mapping.
inline void ScrubCapture(uint8_t* mapped, uint32_t bytes, uint64_t completed, uint64_t& readPackets) {
    if (mapped) memset(mapped, 0, bytes);
    readPackets = completed;
}
#if defined(_KERNEL_MODE) || defined(AC_TEST_CAPTURE)
void RevokeCaptureLocked();
#endif

struct Ring {
    struct Slot { uint8_t pcm[PacketBytes]; uint64_t deadline; uint32_t frames, offset; };
    Slot slots[2];
    uint64_t generation, handleGeneration, sequence, routeUntil, leaseUntil, lastTime;
    uint64_t accepted, published, dropped, deficit, overrun, skipped;
    uint32_t head, count, queued;
    bool opened, used, armed, running, clockFault;

    void Purge() {
        dropped += queued;
        memset(slots, 0, sizeof(slots));
        head = count = queued = 0;
    }
    void Invalidate() {
#if defined(_KERNEL_MODE) || defined(AC_TEST_CAPTURE)
        if (armed) RevokeCaptureLocked();
#endif
        used = opened;
        armed = false;
        routeUntil = leaseUntil = 0;
        Purge();
    }
    void Open() {
        Invalidate();
        opened = true;
        used = false;
        handleGeneration = 0;
    }
    void Close() {
        Invalidate();
        opened = false;
        handleGeneration = 0;
    }
    void SetRunning(bool value) {
        if (running && !value) Invalidate();
        running = value;
    }
    void Observe(uint64_t now) {
        if (now < lastTime || now > (~uint64_t(0)) - RouteLease) clockFault = true;
        if (clockFault || (armed && (now >= routeUntil || now >= leaseUntil))) Invalidate();
        lastTime = now;
        for (uint32_t i = 0; i < count; ++i)
            if (now >= slots[(head + i) % 2].deadline) { Invalidate(); break; }
    }
    Result Fail(Result result) { Invalidate(); return result; }
    Result Exchange(Operation op, const uint8_t* bytes, uint32_t length, uint64_t now, bool cancelled) {
        Observe(now);
        Message m{};
        if (!Decode(op, bytes, length, m)) return Fail(InvalidMessage);
        if (cancelled) return Fail(Cancelled);
        if (!opened || clockFault) return Fail(InvalidState);
        if (op == Query) return Ok;
        if (op == Arm) {
            if (!opened || used || !running || generation == (~uint64_t(0)) || now > (~uint64_t(0)) - RouteLease)
                return Fail(InvalidState);
            used = armed = true;
            handleGeneration = ++generation;
            sequence = 0;
            routeUntil = now + RouteLease;
            leaseUntil = now + ProducerLease;
            return Ok;
        }
        if (m.generation != handleGeneration) return Fail(InvalidMessage);
        if (op == Revoke) { Invalidate(); return Ok; }
        if (!armed) return InvalidState;
        if (op == RefreshRoute) { routeUntil = now + RouteLease; return Ok; }
        if (sequence == (~uint64_t(0)) || m.sequence != sequence + 1 || m.admission > now)
            return Fail(InvalidMessage);
        if (now >= m.deadline) return Fail(Expired);
        if (count == 2) { overrun += m.frames; return Fail(Full); }
        auto& slot = slots[(head + count) % 2];
        // Slots are zeroed at initialization, consumption and purge. Only PCM
        // bytes supplied by this admission need to be written here.
        if (m.payload) memcpy(slot.pcm, bytes + HeaderBytes, m.payload);
        slot.frames = m.frames;
        slot.deadline = m.deadline;
        ++count;
        queued += m.frames;
        accepted += m.frames;
        sequence = m.sequence;
        leaseUntil = now + ProducerLease;
        return Ok;
    }
    void Capture(uint8_t* output, uint64_t now, uint64_t missed) {
        Observe(now);
        if (missed) { skipped += missed * Frames; Purge(); }
        uint32_t copied = 0;
        while (armed && running && count && copied < Frames) {
            auto& slot = slots[head];
            uint32_t available = slot.frames - slot.offset;
            uint32_t take = Frames - copied < available ? Frames - copied : available;
            memcpy(output + copied * 2, slot.pcm + slot.offset * 2, take * 2);
            copied += take;
            slot.offset += take;
            queued -= take;
            if (slot.offset == slot.frames) {
                memset(&slot, 0, sizeof(slot));
                head = (head + 1) % 2;
                --count;
            }
        }
        published += copied;
        deficit += Frames - copied;
        // Every copied byte came from a live slot; zero only the uncovered tail.
        if (copied < Frames) memset(output + copied * 2, 0, (Frames - copied) * 2);
    }
    void Status(uint8_t* output, uint64_t instance, uint64_t position, uint64_t now) const {
        memset(output, 0, StatusBytes);
        Write(output,2,Version); Write(output+2,2,StatusBytes);
        Write(output+4,4,(running ? 1u : 0u) | (armed ? 2u : 0u));
        Write(output+8,8,instance); Write(output+16,8,handleGeneration);
        Write(output+24,4,armed ? (2-count)*Frames : 0); Write(output+28,4,queued);
        Write(output+32,8,position); Write(output+40,8,now);
        Write(output+48,8,accepted); Write(output+56,8,published); Write(output+64,8,dropped);
        Write(output+72,8,deficit); Write(output+80,8,overrun); Write(output+88,8,skipped);
        Write(output+96,8,routeUntil); Write(output+104,8,leaseUntil);
    }
};
}
