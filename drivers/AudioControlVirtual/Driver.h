#pragma once
#include <ntifs.h>
#include <wdmsec.h>
#include <portcls.h>
#include "Transport.h"

constexpr ULONG PoolTag = 'vCuA';
// Static storage is retained until driver unload, including during surprise removal.
extern KSPIN_LOCK Gate;
extern ac::Ring Ring;
extern bool Started, Powered, Quiescing;
extern uint64_t CapturePosition;
extern bool StreamInUse[2];
inline uint64_t Now() { ULONG64 qpc; return KeQueryInterruptTimePrecise(&qpc); }
NTSTATUS InstallEndpoints(PDEVICE_OBJECT device, PIRP irp, PRESOURCELIST resources);
NTSTATUS CreateControl(PDRIVER_OBJECT driver);
void DeleteControl();
void EnableControl();
bool IsControl(PDEVICE_OBJECT device);
NTSTATUS DispatchControl(PDEVICE_OBJECT device, PIRP irp);
void DisableCapture();

NTSTATUS CreateStream(PPORTWAVERTSTREAM port, bool capture, PKSDATAFORMAT format, PMINIPORTWAVERTSTREAM* out);
_Ret_notnull_ void* operator new(size_t, _In_ void* address) noexcept;
void UpdateStreamsLocked(bool available);

bool ValidFormat(PKSDATAFORMAT format, bool capture);
