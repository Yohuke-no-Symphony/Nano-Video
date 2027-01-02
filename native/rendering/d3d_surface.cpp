#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#include <d3d11_1.h>
#include <d3d10.h>
#include <dxgi1_2.h>
#include <wrl/client.h>
#include <mutex>
#include <new>
#include "d3d_surface.h"
#include <memory>
#include <vector>
#include <atomic>
#include <cstdlib>
#include <cstring>

using Microsoft::WRL::ComPtr;

// A disconnected or inaccessible desktop is not evidence of a virtual-only display.
extern "C" __declspec(dllexport) int nv_d3d_virtual_displays() noexcept
{
    try
    {
        UINT32 pathCount = 0;
        UINT32 modeCount = 0;
        if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, &pathCount, &modeCount) != ERROR_SUCCESS ||
            !pathCount || !modeCount) { return -1; }
        std::vector<DISPLAYCONFIG_PATH_INFO> paths(pathCount);
        std::vector<DISPLAYCONFIG_MODE_INFO> modes(modeCount);
        if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, &pathCount, paths.data(), &modeCount, modes.data(), nullptr)
            != ERROR_SUCCESS || !pathCount) { return -1; }
        // Older MinGW headers omit DISPLAYCONFIG_OUTPUT_TECHNOLOGY_INDIRECT_VIRTUAL.
        constexpr auto indirectVirtual = static_cast<DISPLAYCONFIG_VIDEO_OUTPUT_TECHNOLOGY>(17);
        for (UINT32 index = 0; index < pathCount; ++index)
        {
            if (paths[index].targetInfo.outputTechnology != indirectVirtual) { return 0; }
        }
        return 1;
    }
    catch (const std::bad_alloc&)
    {
        return -1;
    }
}

namespace
{
    struct Completion
    {
        ComPtr<ID3D11Device> device;
        void* state;
        void (*notify)(void*, int);
        HANDLE event = CreateEventW(nullptr, FALSE, FALSE, nullptr);
        ~Completion() { if (event) { CloseHandle(event); } }

        static void CALLBACK finish(PTP_CALLBACK_INSTANCE, void* context, PTP_WAIT wait, TP_WAIT_RESULT)
        {
            std::unique_ptr<Completion> item(static_cast<Completion*>(context));
            CloseThreadpoolWait(wait);
            item->notify(item->state, item->device->GetDeviceRemovedReason());
        }
    };
}

// ANGLE submits to this exact D3D11 device. DXGI signals after all previously
// submitted work, without making the EGL context current on a waiting thread.
extern "C" __declspec(dllexport) int nv_gpu_signal(ID3D11Device* device, void* state, void (*notify)(void*, int))
{
    ComPtr<IDXGIDevice2> dxgi;
    if (FAILED(device->QueryInterface(IID_PPV_ARGS(&dxgi)))) { return 0; }
    std::unique_ptr<Completion> item(new(std::nothrow) Completion{device, state, notify});
    if (!item || !item->event) { return 0; }
    auto wait = CreateThreadpoolWait(Completion::finish, item.get(), nullptr);
    if (!wait) { return 0; }
    if (FAILED(dxgi->EnqueueSetEvent(item->event)))
    {
        CloseThreadpoolWait(wait);
        return 0;
    }
    auto event = item.release()->event;
    SetThreadpoolWait(wait, event, nullptr);
    return 1;
}

namespace
{
    constexpr GUID textureHandleKey{0x4988d6fd, 0x6cee, 0x48e1, {0x80, 0x62, 0x31, 0x16, 0x9c, 0xce, 0x24, 0x01}};
    std::atomic<uint64_t> opens{}, hits{}, liveImports{};

    // DXGI can create only one NT handle per resource. Tie its lifetime to the
    // texture, including when it is held in a pool or lent to another context.
    struct TextureHandle final : IUnknown
    {
        LONG references = 1;
        HANDLE value = nullptr;
        std::mutex gate;
        ComPtr<ID3D11Texture2D> window;
        ID3D11Device* windowDevice = nullptr;

        ~TextureHandle()
        {
            if (window)
            {
                window.Reset();
                liveImports.fetch_sub(1, std::memory_order_relaxed);
            }
            if (value) { CloseHandle(value); }
        }

        HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id, void** result) override
        {
            if (!result) { return E_POINTER; }
            *result = nullptr;
            if (id != __uuidof(IUnknown)) { return E_NOINTERFACE; }
            *result = static_cast<IUnknown*>(this);
            AddRef();
            return S_OK;
        }

        ULONG STDMETHODCALLTYPE AddRef() override { return InterlockedIncrement(&references); }

        ULONG STDMETHODCALLTYPE Release() override
        {
            const auto count = InterlockedDecrement(&references);
            if (!count) { delete this; }
            return count;
        }
    };
    ComPtr<TextureHandle> storage(ID3D11Texture2D* texture, bool nt)
    {
        static std::mutex gate;
        std::lock_guard guard(gate);
        ComPtr<TextureHandle> owner;
        UINT size = sizeof(IUnknown*);
        if (SUCCEEDED(texture->GetPrivateData(textureHandleKey, &size, owner.GetAddressOf())))
        {
            return owner;
        }
        owner.Attach(new(std::nothrow) TextureHandle());
        if (!owner) { return nullptr; }
        if (nt)
        {
            ComPtr<IDXGIResource1> resource;
            if (FAILED(texture->QueryInterface(IID_PPV_ARGS(&resource))) ||
                FAILED(resource->CreateSharedHandle(nullptr, DXGI_SHARED_RESOURCE_READ | DXGI_SHARED_RESOURCE_WRITE,
                    nullptr, &owner->value))) { return nullptr; }
        }
        if (FAILED(texture->SetPrivateDataInterface(textureHandleKey, owner.Get()))) { return nullptr; }
        return owner;
    }
}

HANDLE nv::textureHandle(ID3D11Texture2D* texture, bool nt)
{
    if (nt)
    {
        auto owner = storage(texture, true);
        return owner ? owner->value : nullptr;
    }
    ComPtr<IDXGIResource> resource;
    HANDLE handle = nullptr;
    if (FAILED(texture->QueryInterface(IID_PPV_ARGS(&resource))) ||
        FAILED(resource->GetSharedHandle(&handle))) { return nullptr; }
    return handle;
}

extern "C" __declspec(dllexport) ID3D11Device* nv_d3d_device(UINT vendor, UINT* selected, UINT* id, LUID* luid)
{
    ComPtr<IDXGIFactory1> factory;
    if (FAILED(CreateDXGIFactory1(IID_PPV_ARGS(&factory)))) { return nullptr; }
    for (UINT index = 0;; ++index)
    {
        ComPtr<IDXGIAdapter1> adapter;
        if (FAILED(factory->EnumAdapters1(index, &adapter))) { return nullptr; }
        DXGI_ADAPTER_DESC1 description{};
        if (FAILED(adapter->GetDesc1(&description)) || (description.Flags & DXGI_ADAPTER_FLAG_SOFTWARE) ||
            (vendor && description.VendorId != vendor)) { continue; }
        ComPtr<ID3D11Device> device;
        ComPtr<ID3D11DeviceContext> context;
        if (FAILED(D3D11CreateDevice(adapter.Get(), D3D_DRIVER_TYPE_UNKNOWN, nullptr,
            D3D11_CREATE_DEVICE_BGRA_SUPPORT | D3D11_CREATE_DEVICE_VIDEO_SUPPORT, nullptr, 0, D3D11_SDK_VERSION,
            &device, nullptr, &context))) { continue; }
        ComPtr<ID3D10Multithread> threading;
        if (FAILED(context.As(&threading))) { continue; }
        threading->SetMultithreadProtected(TRUE);
        *selected = description.VendorId;
        *id = description.DeviceId;
        *luid = description.AdapterLuid;
        return device.Detach();
    }
}

extern "C" __declspec(dllexport) ID3D11Texture2D* nv_d3d_texture(ID3D11Device* device, UINT width, UINT height, DXGI_FORMAT format)
{
    D3D11_TEXTURE2D_DESC description{};
    description.Width = width;
    description.Height = height;
    description.MipLevels = description.ArraySize = description.SampleDesc.Count = 1;
    description.Format = format;
    description.BindFlags = D3D11_BIND_RENDER_TARGET | D3D11_BIND_SHADER_RESOURCE;
    description.MiscFlags = D3D11_RESOURCE_MISC_SHARED | D3D11_RESOURCE_MISC_SHARED_NTHANDLE;
    ID3D11Texture2D* texture = nullptr;
    if (FAILED(device->CreateTexture2D(&description, nullptr, &texture)))
    {
        description.MiscFlags = D3D11_RESOURCE_MISC_SHARED;
        if (FAILED(device->CreateTexture2D(&description, nullptr, &texture))) { return nullptr; }
    }
    return texture;
}

extern "C" __declspec(dllexport) ID3D11Texture2D* nv_d3d_import(ID3D11Device* target, ID3D11Texture2D* texture)
{
    ComPtr<ID3D11Device> source;
    texture->GetDevice(&source);
    if (source.Get() == target)
    {
        texture->AddRef();
        return texture;
    }
    D3D11_TEXTURE2D_DESC description{};
    texture->GetDesc(&description);
    const bool nt = (description.MiscFlags & D3D11_RESOURCE_MISC_SHARED_NTHANDLE) != 0;
    const auto* option = std::getenv("NANOVIDEO_D3D11_IMPORT_CACHE");
    ComPtr<TextureHandle> owner;
    std::unique_lock<std::mutex> guard;
    if (!option || std::strcmp(option, "0") != 0)
    {
        owner = storage(texture, nt);
        if (owner)
        {
            guard = std::unique_lock(owner->gate);
            if (owner->windowDevice == target && owner->window)
            {
                hits.fetch_add(1, std::memory_order_relaxed);
                owner->window->AddRef();
                return owner->window.Get();
            }
        }
    }
    HANDLE handle = nt && owner ? owner->value : nv::textureHandle(texture, nt);
    if (!handle) { return nullptr; }
    ID3D11Texture2D* result = nullptr;
    if (nt)
    {
        ComPtr<ID3D11Device1> device;
        if (FAILED(target->QueryInterface(IID_PPV_ARGS(&device))) ||
            FAILED(device->OpenSharedResource1(handle, IID_PPV_ARGS(&result)))) { return nullptr; }
    }
    else if (FAILED(target->OpenSharedResource(handle, IID_PPV_ARGS(&result)))) { return nullptr; }
    opens.fetch_add(1, std::memory_order_relaxed);
    if (owner)
    {
        // Keep one device-local alias per pooled producer texture. Every caller still owns
        // a separate reference, so replacing the window cannot invalidate an earlier draw.
        if (!owner->window) { liveImports.fetch_add(1, std::memory_order_relaxed); }
        owner->window = result;
        owner->windowDevice = target;
    }
    return result;
}

extern "C" __declspec(dllexport) void nv_d3d_import_counts(uint64_t* opened, uint64_t* reused, uint64_t* live)
{
    *opened = opens.load(std::memory_order_relaxed);
    *reused = hits.load(std::memory_order_relaxed);
    *live = liveImports.load(std::memory_order_relaxed);
}
