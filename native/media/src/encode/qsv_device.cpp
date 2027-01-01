#include "encoding.h"
#include <d3d11.h>
#include <d3d10.h>
#include <wrl/client.h>
#include <vpl/mfxdispatcher.h>
extern "C" {
#include <libavutil/hwcontext_qsv.h>
}

namespace nv::encode
{
namespace
{
void CloseIntelSession(AVHWDeviceContext *device)
{
    auto *qsv = static_cast<AVQSVDeviceContext *>(device->hwctx);
    if (qsv->session)
    {
        MFXClose(qsv->session);
    }
    if (qsv->loader)
    {
        MFXUnload(static_cast<mfxLoader>(qsv->loader));
    }
    static_cast<ID3D11Device *>(device->user_opaque)->Release();
}
}

void BindIntelSession(void *device, uint32_t deviceId, AVCodecContext *codec)
{
    // A service session can report a different LUID from the driver. Select
    // the Intel implementation by PCI ID and bind the actual D3D11 device.
    codec->hw_device_ctx = av_hwdevice_ctx_alloc(AV_HWDEVICE_TYPE_QSV);
    if (!codec->hw_device_ctx)
    {
        throw std::bad_alloc();
    }
    auto *hardware = reinterpret_cast<AVHWDeviceContext *>(codec->hw_device_ctx->data);
    static_cast<ID3D11Device *>(device)->AddRef();
    hardware->user_opaque = device;
    hardware->free = CloseIntelSession;
    auto *qsv = static_cast<AVQSVDeviceContext *>(hardware->hwctx);
    mfxLoader loader = MFXLoad();
    Require(loader, "Load Intel oneVPL");
    qsv->loader = loader;
    auto config = MFXCreateConfig(loader);
    Require(config, "Create Intel oneVPL hardware configuration");
    mfxVariant value{};
    value.Type = MFX_VARIANT_TYPE_U32;
    auto filter = [&](const char *key, mfxU32 id)
    {
        value.Data.U32 = id;
        Require(MFXSetConfigFilterProperty(config, reinterpret_cast<const mfxU8 *>(key), value) == MFX_ERR_NONE,
            "Configure Intel oneVPL hardware selection");
    };
    filter("mfxImplDescription.Impl", MFX_IMPL_TYPE_HARDWARE);
    filter("mfxImplDescription.AccelerationMode", MFX_ACCEL_MODE_VIA_D3D11);
    filter("mfxImplDescription.VendorID", 0x8086);
    value.Type = MFX_VARIANT_TYPE_U16;
    value.Data.U16 = static_cast<mfxU16>(deviceId);
    constexpr auto key = "mfxImplDescription.mfxDeviceDescription.DeviceID";
    Require(MFXSetConfigFilterProperty(config, reinterpret_cast<const mfxU8 *>(key), value) == MFX_ERR_NONE,
        "Select Intel render adapter");
    Require(MFXCreateSession(loader, 0, &qsv->session) == MFX_ERR_NONE, "Open Intel hardware session");
    Require(MFXVideoCORE_SetHandle(qsv->session, MFX_HANDLE_D3D11_DEVICE, device) == MFX_ERR_NONE,
        "Bind Intel session to the rendering device");
    // FFmpeg queries the bound handle during initialization. Avoid a second
    // GetHandle: Intel runtime versions disagree on ownership of that reference.
    Check(av_hwdevice_ctx_init(codec->hw_device_ctx), "Initialize bound Intel QSV hardware device");
}

void OpenIntelUploadSession(AVCodecContext *codec)
{
    // CPU sources still need a hardware QSV session when the system dispatcher
    // cannot match a service-session LUID. Keep the codec's CPU input format.
    using Microsoft::WRL::ComPtr;
    ComPtr<IDXGIFactory1> factory;
    Require(SUCCEEDED(CreateDXGIFactory1(IID_PPV_ARGS(&factory))), "Enumerate QSV adapters");
    for (UINT index = 0;; ++index)
    {
        ComPtr<IDXGIAdapter1> adapter;
        Require(SUCCEEDED(factory->EnumAdapters1(index, &adapter)), "No usable Intel QSV adapter");
        DXGI_ADAPTER_DESC1 desc{};
        if (FAILED(adapter->GetDesc1(&desc)) || desc.VendorId != 0x8086 || (desc.Flags & DXGI_ADAPTER_FLAG_SOFTWARE))
        {
            continue;
        }
        ComPtr<ID3D11Device> device;
        ComPtr<ID3D11DeviceContext> context;
        ComPtr<ID3D10Multithread> threading;
        if (SUCCEEDED(D3D11CreateDevice(adapter.Get(), D3D_DRIVER_TYPE_UNKNOWN, nullptr,
            D3D11_CREATE_DEVICE_VIDEO_SUPPORT | D3D11_CREATE_DEVICE_BGRA_SUPPORT, nullptr, 0, D3D11_SDK_VERSION,
            &device, nullptr, &context)) && SUCCEEDED(context.As(&threading)))
        {
            threading->SetMultithreadProtected(TRUE);
            BindIntelSession(device.Get(), desc.DeviceId, codec);
            return;
        }
    }
}
}
