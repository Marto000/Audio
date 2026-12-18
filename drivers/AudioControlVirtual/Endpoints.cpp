#include <ntifs.h>
#include <initguid.h>
#include "Driver.h"

// Endpoint-specific names are stable, and independent of the system KS category GUIDs.
DEFINE_GUID(CapturePinName, 0x9d483fc9,0x2a84,0x4ab3,0x97,0xaa,0x84,0x20,0x55,0xee,0x26,0x61);
DEFINE_GUID(RenderPinName, 0x89e55ae8,0x6944,0x4955,0xab,0x1c,0x39,0x96,0x2c,0x9a,0x56,0xbe);

static KSDATARANGE Analog = { sizeof(KSDATARANGE), 0, 0, 0,
    STATICGUIDOF(KSDATAFORMAT_TYPE_AUDIO), STATICGUIDOF(KSDATAFORMAT_SUBTYPE_ANALOG),
    STATICGUIDOF(KSDATAFORMAT_SPECIFIER_NONE) };
static KSDATARANGE_AUDIO Mono = { { sizeof(KSDATARANGE_AUDIO), 0, 2, 0,
    STATICGUIDOF(KSDATAFORMAT_TYPE_AUDIO), STATICGUIDOF(KSDATAFORMAT_SUBTYPE_PCM),
    STATICGUIDOF(KSDATAFORMAT_SPECIFIER_WAVEFORMATEX) }, 1, 16, 16, 48000, 48000 };
static KSDATARANGE_AUDIO Stereo = { { sizeof(KSDATARANGE_AUDIO), 0, 4, 0,
    STATICGUIDOF(KSDATAFORMAT_TYPE_AUDIO), STATICGUIDOF(KSDATAFORMAT_SUBTYPE_PCM),
    STATICGUIDOF(KSDATAFORMAT_SPECIFIER_WAVEFORMATEX) }, 2, 16, 16, 48000, 48000 };
static PKSDATARANGE AnalogRanges[] = { &Analog };
static PKSDATARANGE MonoRanges[] = { &Mono.DataRange };
static PKSDATARANGE StereoRanges[] = { &Stereo.DataRange };

static PCPIN_DESCRIPTOR CaptureTopology[] = {
    { 0,0,0,nullptr,{0,nullptr,0,nullptr,1,AnalogRanges,KSPIN_DATAFLOW_IN,KSPIN_COMMUNICATION_NONE,&KSNODETYPE_MICROPHONE,&CapturePinName,0} },
    { 0,0,0,nullptr,{0,nullptr,0,nullptr,1,AnalogRanges,KSPIN_DATAFLOW_OUT,KSPIN_COMMUNICATION_NONE,&KSCATEGORY_AUDIO,nullptr,0} }
};
static PCPIN_DESCRIPTOR RenderTopology[] = {
    { 0,0,0,nullptr,{0,nullptr,0,nullptr,1,AnalogRanges,KSPIN_DATAFLOW_IN,KSPIN_COMMUNICATION_NONE,&KSCATEGORY_AUDIO,nullptr,0} },
    { 0,0,0,nullptr,{0,nullptr,0,nullptr,1,AnalogRanges,KSPIN_DATAFLOW_OUT,KSPIN_COMMUNICATION_NONE,&KSNODETYPE_SPEAKER,&RenderPinName,0} }
};
static PCPIN_DESCRIPTOR CaptureWave[] = {
    { 0,0,0,nullptr,{0,nullptr,0,nullptr,1,AnalogRanges,KSPIN_DATAFLOW_IN,KSPIN_COMMUNICATION_NONE,&KSCATEGORY_AUDIO,nullptr,0} },
    { 1,1,0,nullptr,{0,nullptr,0,nullptr,1,MonoRanges,KSPIN_DATAFLOW_OUT,KSPIN_COMMUNICATION_SINK,&KSCATEGORY_AUDIO,nullptr,0} }
};
static PCPIN_DESCRIPTOR RenderWave[] = {
    { 1,1,0,nullptr,{0,nullptr,0,nullptr,1,StereoRanges,KSPIN_DATAFLOW_IN,KSPIN_COMMUNICATION_SINK,&KSCATEGORY_AUDIO,nullptr,0} },
    { 0,0,0,nullptr,{0,nullptr,0,nullptr,1,AnalogRanges,KSPIN_DATAFLOW_OUT,KSPIN_COMMUNICATION_NONE,&KSCATEGORY_AUDIO,nullptr,0} }
};
DEFINE_GUID(ProductId, 0x7cf151ca,0x684f,0x42c7,0xa0,0x52,0xb4,0x30,0x2d,0x22,0x9c,0x05);
DEFINE_GUID(ManufacturerId, 0x8efd7348,0x3f7f,0x4ca6,0xb7,0x3a,0xe8,0x61,0x56,0xef,0x52,0xa9);

static NTSTATUS EndpointProperty(PPCPROPERTY_REQUEST request, bool capture) {
    const auto id = request->PropertyItem->Id;
    const bool general = IsEqualGUIDAligned(*request->PropertyItem->Set, KSPROPSETID_General);
    const ULONG access = (general ? KSPROPERTY_TYPE_GET : KSPROPERTY_TYPE_SET) | KSPROPERTY_TYPE_BASICSUPPORT;
    if (request->Verb & KSPROPERTY_TYPE_BASICSUPPORT) {
        if (request->ValueSize < sizeof(ULONG) || !request->Value) {
            request->ValueSize = sizeof(ULONG);
            return STATUS_BUFFER_TOO_SMALL;
        }
        if (request->ValueSize >= sizeof(KSPROPERTY_DESCRIPTION)) {
            auto description = static_cast<PKSPROPERTY_DESCRIPTION>(request->Value);
            RtlZeroMemory(description, sizeof(*description));
            description->AccessFlags = access;
            description->DescriptionSize = sizeof(*description);
            description->PropTypeSet.Set = KSPROPTYPESETID_General;
            description->PropTypeSet.Id = 0xffff; // VT_ILLEGAL: variable/structured data.
            request->ValueSize = sizeof(*description);
        } else {
            RtlCopyMemory(request->Value, &access, sizeof(access));
            request->ValueSize = sizeof(access);
        }
        return STATUS_SUCCESS;
    }
    if (general && id == KSPROPERTY_GENERAL_COMPONENTID && (request->Verb & KSPROPERTY_TYPE_GET)) {
        if (!request->ValueSize) { request->ValueSize = sizeof(KSCOMPONENTID); return STATUS_BUFFER_OVERFLOW; }
        if (request->ValueSize < sizeof(KSCOMPONENTID) || !request->Value) return STATUS_BUFFER_TOO_SMALL;
        KSCOMPONENTID component = { ManufacturerId, ProductId, capture ? CapturePinName : RenderPinName,
            capture ? CapturePinName : RenderPinName, 1, 0 };
        RtlCopyMemory(request->Value, &component, sizeof(component));
        request->ValueSize = sizeof(component);
        return STATUS_SUCCESS;
    }
    if (!general && id == KSPROPERTY_PIN_PROPOSEDATAFORMAT && (request->Verb & KSPROPERTY_TYPE_SET)) {
        if (request->InstanceSize < sizeof(ULONG) || !request->Instance || !request->Value ||
            request->ValueSize != sizeof(KSDATAFORMAT_WAVEFORMATEXTENSIBLE)) return STATUS_INVALID_PARAMETER;
        ULONG pin;
        RtlCopyMemory(&pin, request->Instance, sizeof(pin));
        if (pin != (capture ? 1u : 0u)) return STATUS_INVALID_PARAMETER;
        return ValidFormat(static_cast<PKSDATAFORMAT>(request->Value), capture) ? STATUS_SUCCESS : STATUS_NO_MATCH;
    }
    return STATUS_INVALID_DEVICE_REQUEST;
}
static NTSTATUS CaptureProperty(PPCPROPERTY_REQUEST request) { return EndpointProperty(request, true); }
static NTSTATUS RenderProperty(PPCPROPERTY_REQUEST request) { return EndpointProperty(request, false); }
static PCPROPERTY_ITEM CaptureProperties[] = {
    { &KSPROPSETID_General, KSPROPERTY_GENERAL_COMPONENTID, KSPROPERTY_TYPE_GET | KSPROPERTY_TYPE_BASICSUPPORT, CaptureProperty },
    { &KSPROPSETID_Pin, KSPROPERTY_PIN_PROPOSEDATAFORMAT, KSPROPERTY_TYPE_SET | KSPROPERTY_TYPE_BASICSUPPORT, CaptureProperty }
};
static PCPROPERTY_ITEM RenderProperties[] = {
    { &KSPROPSETID_General, KSPROPERTY_GENERAL_COMPONENTID, KSPROPERTY_TYPE_GET | KSPROPERTY_TYPE_BASICSUPPORT, RenderProperty },
    { &KSPROPSETID_Pin, KSPROPERTY_PIN_PROPOSEDATAFORMAT, KSPROPERTY_TYPE_SET | KSPROPERTY_TYPE_BASICSUPPORT, RenderProperty }
};
DEFINE_PCAUTOMATION_TABLE_PROP(CaptureAutomation, CaptureProperties);
DEFINE_PCAUTOMATION_TABLE_PROP(RenderAutomation, RenderProperties);

static PCCONNECTION_DESCRIPTOR Connection = { PCFILTER_NODE, 0, PCFILTER_NODE, 1 };
static PCNODE_DESCRIPTOR Adc = { 0, nullptr, &KSNODETYPE_ADC, nullptr };
static PCNODE_DESCRIPTOR Dac = { 0, nullptr, &KSNODETYPE_DAC, nullptr };
static PCCONNECTION_DESCRIPTOR WaveConnections[] = {
    { PCFILTER_NODE, 0, 0, 1 },
    { 0, 0, PCFILTER_NODE, 1 }
};
static PCFILTER_DESCRIPTOR Descriptions[] = {
    {0,nullptr,sizeof(PCPIN_DESCRIPTOR),2,RenderTopology,0,0,nullptr,1,&Connection,0,nullptr},
    {0,nullptr,sizeof(PCPIN_DESCRIPTOR),2,CaptureTopology,0,0,nullptr,1,&Connection,0,nullptr},
    {0,&RenderAutomation,sizeof(PCPIN_DESCRIPTOR),2,RenderWave,sizeof(PCNODE_DESCRIPTOR),1,&Dac,2,WaveConnections,0,nullptr},
    {0,&CaptureAutomation,sizeof(PCPIN_DESCRIPTOR),2,CaptureWave,sizeof(PCNODE_DESCRIPTOR),1,&Adc,2,WaveConnections,0,nullptr}
};
class Endpoint final : public IMiniportWaveRT, public IMiniportTopology {
    LONG refs = 1;
    const bool wave, capture;
public:
    Endpoint(bool isWave, bool isCapture) : wave(isWave), capture(isCapture) {}
    NTSTATUS QueryInterface(REFIID id, PVOID* out) override {
        *out = nullptr;
        if (IsEqualGUIDAligned(id, IID_IUnknown) || IsEqualGUIDAligned(id, IID_IMiniport))
            *out = wave ? static_cast<IMiniport*>(static_cast<IMiniportWaveRT*>(this)) :
                          static_cast<IMiniport*>(static_cast<IMiniportTopology*>(this));
        else if (wave && IsEqualGUIDAligned(id, IID_IMiniportWaveRT))
            *out = static_cast<IMiniportWaveRT*>(this);
        else if (!wave && IsEqualGUIDAligned(id, IID_IMiniportTopology))
            *out = static_cast<IMiniportTopology*>(this);
        else return STATUS_NOINTERFACE;
        AddRef();
        return STATUS_SUCCESS;
    }
    ULONG AddRef() override { return ULONG(InterlockedIncrement(&refs)); }
    ULONG Release() override {
        LONG remaining = InterlockedDecrement(&refs);
        if (!remaining) { this->~Endpoint(); ExFreePoolWithTag(this, PoolTag); }
        return ULONG(remaining);
    }
    NTSTATUS GetDescription(PPCFILTER_DESCRIPTOR* description) override {
        *description = &Descriptions[(wave ? 2 : 0) + (capture ? 1 : 0)];
        return STATUS_SUCCESS;
    }
    NTSTATUS DataRangeIntersection(ULONG pin, PKSDATARANGE range, PKSDATARANGE matching,
        ULONG length, PVOID output, PULONG required) override {
        *required = 0;
        if (!wave || pin != (capture ? 1u : 0u)) return STATUS_NOT_IMPLEMENTED;
        if (!range || !matching || range->FormatSize < sizeof(KSDATARANGE_AUDIO) ||
            matching->FormatSize < sizeof(KSDATARANGE_AUDIO) ||
            !IsEqualGUIDAligned(range->MajorFormat, KSDATAFORMAT_TYPE_AUDIO) ||
            !IsEqualGUIDAligned(range->SubFormat, KSDATAFORMAT_SUBTYPE_PCM) ||
            !IsEqualGUIDAligned(range->Specifier, KSDATAFORMAT_SPECIFIER_WAVEFORMATEX) ||
            !IsEqualGUIDAligned(matching->SubFormat, KSDATAFORMAT_SUBTYPE_PCM)) return STATUS_NO_MATCH;
        const auto audio = reinterpret_cast<PKSDATARANGE_AUDIO>(range);
        const USHORT channels = capture ? 1 : 2;
        if (audio->MaximumChannels < channels || audio->MinimumBitsPerSample > 16 ||
            audio->MaximumBitsPerSample < 16 || audio->MinimumSampleFrequency > 48000 ||
            audio->MaximumSampleFrequency < 48000) return STATUS_NO_MATCH;
        *required = sizeof(KSDATAFORMAT_WAVEFORMATEXTENSIBLE);
        if (!length) return STATUS_BUFFER_OVERFLOW;
        if (length < *required || !output) return STATUS_BUFFER_TOO_SMALL;
        auto format = static_cast<PKSDATAFORMAT_WAVEFORMATEXTENSIBLE>(output);
        RtlZeroMemory(format, sizeof(*format));
        format->DataFormat.FormatSize = sizeof(*format);
        format->DataFormat.SampleSize = channels * 2;
        format->DataFormat.MajorFormat = KSDATAFORMAT_TYPE_AUDIO;
        format->DataFormat.SubFormat = KSDATAFORMAT_SUBTYPE_PCM;
        format->DataFormat.Specifier = KSDATAFORMAT_SPECIFIER_WAVEFORMATEX;
        auto& w = format->WaveFormatExt;
        w.Format.wFormatTag = WAVE_FORMAT_EXTENSIBLE;
        w.Format.nChannels = channels;
        w.Format.nSamplesPerSec = 48000;
        w.Format.nAvgBytesPerSec = 48000u * channels * 2;
        w.Format.nBlockAlign = USHORT(channels * 2);
        w.Format.wBitsPerSample = w.Samples.wValidBitsPerSample = 16;
        w.Format.cbSize = sizeof(WAVEFORMATEXTENSIBLE) - sizeof(WAVEFORMATEX);
        w.dwChannelMask = capture ? KSAUDIO_SPEAKER_MONO : KSAUDIO_SPEAKER_STEREO;
        w.SubFormat = KSDATAFORMAT_SUBTYPE_PCM;
        return STATUS_SUCCESS;
    }
    NTSTATUS Init(PUNKNOWN, PRESOURCELIST, PPORTWAVERT) override { return STATUS_SUCCESS; }
    NTSTATUS Init(PUNKNOWN, PRESOURCELIST, PPORTTOPOLOGY) override { return STATUS_SUCCESS; }
    NTSTATUS GetDeviceDescription(PDEVICE_DESCRIPTION description) override {
        RtlZeroMemory(description, sizeof(*description));
        description->Version = DEVICE_DESCRIPTION_VERSION;
        description->Master = TRUE;
        description->ScatterGather = TRUE;
        description->Dma32BitAddresses = TRUE;
        description->InterfaceType = PCIBus;
        return STATUS_SUCCESS;
    }
    NTSTATUS NewStream(PMINIPORTWAVERTSTREAM* out, PPORTWAVERTSTREAM port, ULONG pin,
                       BOOLEAN isCapture, PKSDATAFORMAT format) override {
        *out = nullptr;
        if (!wave || (isCapture != FALSE) != capture || pin != (capture ? 1u : 0u) || !port)
            return STATUS_INVALID_PARAMETER;
        return CreateStream(port, capture, format, out);
    }
};

static WCHAR Names[][24] = {L"ACRenderTopology", L"ACCaptureTopology", L"ACRenderWave", L"ACCaptureWave"};
NTSTATUS InstallEndpoints(PDEVICE_OBJECT device, PIRP irp, PRESOURCELIST resources) {
    PPORT ports[4]{};
    unsigned registered = 0;
    bool renderConnected = false;
    NTSTATUS status = STATUS_SUCCESS;
    for (unsigned i = 0; i < ARRAYSIZE(ports); ++i) {
        const bool wave = i >= 2, capture = (i % 2) != 0;
        status = PcNewPort(&ports[i], wave ? CLSID_PortWaveRT : CLSID_PortTopology);
        if (!NT_SUCCESS(status)) break;
        auto memory = ExAllocatePool2(POOL_FLAG_NON_PAGED, sizeof(Endpoint), PoolTag);
        if (!memory) { status = STATUS_INSUFFICIENT_RESOURCES; break; }
        auto endpoint = new(memory) Endpoint(wave, capture);
        PUNKNOWN unknown = wave ? static_cast<PUNKNOWN>(static_cast<IMiniportWaveRT*>(endpoint)) :
            static_cast<IMiniportTopology*>(endpoint);
        status = ports[i]->Init(device, irp, unknown, nullptr, resources);
        unknown->Release();
        if (!NT_SUCCESS(status)) break;
        status = PcRegisterSubdevice(device, Names[i], ports[i]);
        if (!NT_SUCCESS(status)) break;
        ++registered;
    }
    if (NT_SUCCESS(status)) {
        status = PcRegisterPhysicalConnection(device, ports[2], 1, ports[0], 0);
        renderConnected = NT_SUCCESS(status);
    }
    if (NT_SUCCESS(status)) status = PcRegisterPhysicalConnection(device, ports[1], 1, ports[3], 0);
    if (!NT_SUCCESS(status)) {
        if (renderConnected) {
            PUNREGISTERPHYSICALCONNECTION unregister = nullptr;
            if (NT_SUCCESS(ports[2]->QueryInterface(IID_IUnregisterPhysicalConnection, reinterpret_cast<PVOID*>(&unregister)))) {
                unregister->UnregisterPhysicalConnection(device, ports[2], 1, ports[0], 0);
                unregister->Release();
            }
        }
        while (registered) {
            auto port = ports[--registered];
            PUNREGISTERSUBDEVICE unregister = nullptr;
            if (NT_SUCCESS(port->QueryInterface(IID_IUnregisterSubdevice, reinterpret_cast<PVOID*>(&unregister)))) {
                unregister->UnregisterSubdevice(device, port);
                unregister->Release();
            }
        }
    }
    for (auto port : ports) if (port) port->Release();
    return status;
}
