#include "gpu_conversion.h"
#include "nv12_shader.h"
#include <windows.h>
#include <d3d11.h>
#include <d3d10.h>
#include <d3dcompiler.h>
#include <string>
extern "C"
{
#include <libavutil/frame.h>
#include <libavutil/hwcontext.h>
#include <libavutil/hwcontext_d3d11va.h>
}

namespace nanovideo::media
{
namespace
{
template<class T>
struct Com
{
    T *value = nullptr;
    Com() = default;
    Com(const Com &) = delete;
    Com &operator=(const Com &) = delete;
    ~Com() { Reset(); }
    void Reset()
    {
        if (value) { value->Release(); value = nullptr; }
    }
    T *operator->() const { return value; }
};

constexpr char SHADER[] = R"(
Texture2D<float> yPlane : register(t0);
Texture2D<float2> uvPlane : register(t1);
Texture3D<uint4> table : register(t2);
Texture2D<uint4> pairs : register(t3);
#define READ_Y(p) int(yPlane.Load(int3(p, 0)) * 255.0f + 0.5f)
#define READ_UV(p) int2(uvPlane.Load(int3(p, 0)) * 255.0f + 0.5f)
#define READ_LUT(p) int3(table.Load(int4(p, 0)).rgb)
#define READ_PAIR(p) int4(pairs.Load(int3(p, 0)))
cbuffer Conversion : register(b0) { int4 geometry; int4 luma; int4 coeff; int4 expand; };
float4 vertex(uint id : SV_VertexID) : SV_Position
{
    return float4(id == 1 ? 3.0 : -1.0, id == 2 ? -3.0 : 1.0, 0, 1);
}
uint4 applyTransfer(float4 position : SV_Position) : SV_Target
{
    int2 dst = int2(position.xy);
)";

constexpr char OUTPUT[] = R"(
    return uint4(result);
}
float4 pixel(float4 position : SV_Position) : SV_Target
{
    int2 dst = int2(position.xy);
)";

class D3DConverter final : public GpuConverter
{
    Com<ID3D11Device> device;
    Com<ID3D11DeviceContext> immediate, deferred;
    Com<ID3D11VertexShader> vertex;
    Com<ID3D11PixelShader> pixel, transfer;
    Com<ID3D11Buffer> constants;
    Com<ID3D11Texture2D> planes;
    Com<ID3D11ShaderResourceView> y, uv, table, pairs;
    Com<ID3D11RenderTargetView> pairTarget;
    Com<ID3D11Query> completed;

    bool PrepareTransfer(UINT width, UINT height)
    {
        if (!table.value)
        {
            const auto *data = TransferTable();
            if (!data) { return false; }
            const D3D11_TEXTURE3D_DESC desc{LUT_SIDE, LUT_SIDE, LUT_SIDE, 1, DXGI_FORMAT_R16G16B16A16_UINT,
                D3D11_USAGE_IMMUTABLE, D3D11_BIND_SHADER_RESOURCE, 0, 0};
            const D3D11_SUBRESOURCE_DATA source{data, LUT_SIDE * 8, LUT_SIDE * LUT_SIDE * 8};
            Com<ID3D11Texture3D> texture;
            if (FAILED(device->CreateTexture3D(&desc, &source, &texture.value)) ||
                FAILED(device->CreateShaderResourceView(texture.value, nullptr, &table.value))) { return false; }
        }
        if (pairs.value && pairTarget.value) { return true; }
        pairs.Reset();
        pairTarget.Reset();
        const D3D11_TEXTURE2D_DESC desc{width, height, 1, 1, DXGI_FORMAT_R16G16B16A16_UINT, {1, 0},
            D3D11_USAGE_DEFAULT, D3D11_BIND_SHADER_RESOURCE | D3D11_BIND_RENDER_TARGET, 0, 0};
        Com<ID3D11Texture2D> texture;
        return SUCCEEDED(device->CreateTexture2D(&desc, nullptr, &texture.value)) &&
            SUCCEEDED(device->CreateRenderTargetView(texture.value, nullptr, &pairTarget.value)) &&
            SUCCEEDED(device->CreateShaderResourceView(texture.value, nullptr, &pairs.value));
    }

    bool PreparePlanes(UINT width, UINT height)
    {
        if (planes.value && y.value && uv.value)
        {
            D3D11_TEXTURE2D_DESC size{};
            planes->GetDesc(&size);
            if (size.Width == width && size.Height == height) { return true; }
        }
        y.Reset();
        uv.Reset();
        pairs.Reset();
        pairTarget.Reset();
        planes.Reset();
        const D3D11_TEXTURE2D_DESC desc{width, height, 1, 1, DXGI_FORMAT_NV12, {1, 0},
            D3D11_USAGE_DEFAULT, D3D11_BIND_SHADER_RESOURCE, 0, 0};
        if (FAILED(device->CreateTexture2D(&desc, nullptr, &planes.value))) { return false; }
        D3D11_SHADER_RESOURCE_VIEW_DESC view{};
        view.ViewDimension = D3D11_SRV_DIMENSION_TEXTURE2D;
        view.Texture2D.MipLevels = 1;
        view.Format = DXGI_FORMAT_R8_UNORM;
        if (FAILED(device->CreateShaderResourceView(planes.value, &view, &y.value))) { return false; }
        view.Format = DXGI_FORMAT_R8G8_UNORM;
        return SUCCEEDED(device->CreateShaderResourceView(planes.value, &view, &uv.value));
    }

public:
    bool Initialize(ID3D11Device *source)
    {
        if (source->GetCreationFlags() & D3D11_CREATE_DEVICE_SINGLETHREADED) { return false; }
        Com<ID3D10Multithread> protection;
        if (FAILED(source->QueryInterface(__uuidof(ID3D10Multithread),
            reinterpret_cast<void **>(&protection.value)))) { return false; }
        protection->SetMultithreadProtected(TRUE);
        source->AddRef();
        device.value = source;
        device->GetImmediateContext(&immediate.value);
        if (FAILED(device->CreateDeferredContext(0, &deferred.value))) { return false; }
        const auto shader = std::string(SHADER) + TRANSFER_SHADER + OUTPUT + NV12_SHADER + " return result; }";
        Com<ID3DBlob> vs, ps, lut;
        if (FAILED(D3DCompile(shader.data(), shader.size(), nullptr, nullptr, nullptr, "vertex", "vs_5_0",
                0, 0, &vs.value, nullptr)) ||
            FAILED(D3DCompile(shader.data(), shader.size(), nullptr, nullptr, nullptr, "pixel", "ps_5_0",
                0, 0, &ps.value, nullptr)) ||
            FAILED(D3DCompile(shader.data(), shader.size(), nullptr, nullptr, nullptr, "applyTransfer", "ps_5_0",
                0, 0, &lut.value, nullptr)) ||
            FAILED(device->CreateVertexShader(vs->GetBufferPointer(), vs->GetBufferSize(), nullptr, &vertex.value)) ||
            FAILED(device->CreatePixelShader(lut->GetBufferPointer(), lut->GetBufferSize(), nullptr, &transfer.value)) ||
            FAILED(device->CreatePixelShader(ps->GetBufferPointer(), ps->GetBufferSize(), nullptr, &pixel.value)))
        {
            return false;
        }
        const D3D11_BUFFER_DESC buffer{sizeof(Conversion), D3D11_USAGE_DEFAULT, D3D11_BIND_CONSTANT_BUFFER, 0, 0, 0};
        const D3D11_QUERY_DESC query{D3D11_QUERY_EVENT, 0};
        return SUCCEEDED(device->CreateBuffer(&buffer, nullptr, &constants.value)) &&
            SUCCEEDED(device->CreateQuery(&query, &completed.value));
    }

    AVBufferRef *CreateDecoderDevice() const noexcept override
    {
        auto *ref = av_hwdevice_ctx_alloc(AV_HWDEVICE_TYPE_D3D11VA);
        if (!ref) { return nullptr; }
        auto *context = reinterpret_cast<AVHWDeviceContext *>(ref->data);
        auto *hardware = static_cast<AVD3D11VADeviceContext *>(context->hwctx);
        device->AddRef();
        hardware->device = device.value;
        if (av_hwdevice_ctx_init(ref) < 0) { av_buffer_unref(&ref); }
        return ref;
    }

    VideoTexture Convert(const AVFrame &frame, const Conversion &params) override
    {
        if (frame.format != AV_PIX_FMT_D3D11 || !frame.data[0]) { return {}; }
        auto *surface = reinterpret_cast<ID3D11Texture2D *>(frame.data[0]);
        Com<ID3D11Device> owner;
        surface->GetDevice(&owner.value);
        if (owner.value != device.value) { return {}; }
        D3D11_TEXTURE2D_DESC source{};
        surface->GetDesc(&source);
        const auto slice = reinterpret_cast<uintptr_t>(frame.data[1]);
        if (source.Format != DXGI_FORMAT_NV12 || source.MipLevels != 1 || slice >= source.ArraySize ||
            source.Width < static_cast<UINT>(frame.width) || source.Height < static_cast<UINT>(frame.height) ||
            !PreparePlanes(source.Width, source.Height)) { return {}; }

        if (params.transfer && !PrepareTransfer(frame.width / 2, frame.height)) { return {}; }
        D3D11_TEXTURE2D_DESC desc{static_cast<UINT>(params.width), static_cast<UINT>(params.height), 1, 1,
            DXGI_FORMAT_B8G8R8A8_UNORM, {1, 0}, D3D11_USAGE_DEFAULT,
            D3D11_BIND_SHADER_RESOURCE | D3D11_BIND_RENDER_TARGET, 0,
            D3D11_RESOURCE_MISC_SHARED | D3D11_RESOURCE_MISC_SHARED_NTHANDLE};
        Com<ID3D11Texture2D> image;
        Com<ID3D11RenderTargetView> target;
        if (FAILED(device->CreateTexture2D(&desc, nullptr, &image.value)))
        {
            desc.MiscFlags = D3D11_RESOURCE_MISC_SHARED;
            if (FAILED(device->CreateTexture2D(&desc, nullptr, &image.value))) { return {}; }
        }
        if (FAILED(device->CreateRenderTargetView(image.value, nullptr, &target.value))) { return {}; }

        // D3D11_BIND_DECODER arrays cannot be sampled directly. Copy just this slice on
        // the same GPU into reusable NV12 planes, preserving the decoder's row padding.
        deferred->CopySubresourceRegion(planes.value, 0, 0, 0, 0, surface, static_cast<UINT>(slice), nullptr);
        deferred->UpdateSubresource(constants.value, 0, nullptr, &params, 0, 0);
        const D3D11_VIEWPORT viewport{0, 0, static_cast<float>(params.width), static_cast<float>(params.height), 0, 1};
        deferred->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
        deferred->VSSetShader(vertex.value, nullptr, 0);
        deferred->PSSetConstantBuffers(0, 1, &constants.value);
        ID3D11ShaderResourceView *views[]{y.value, uv.value, table.value};
        deferred->PSSetShaderResources(0, 3, views);
        if (params.transfer)
        {
            const D3D11_VIEWPORT pairViewport{0, 0, static_cast<float>(frame.width / 2),
                static_cast<float>(frame.height), 0, 1};
            deferred->RSSetViewports(1, &pairViewport);
            deferred->PSSetShader(transfer.value, nullptr, 0);
            deferred->OMSetRenderTargets(1, &pairTarget.value, nullptr);
            deferred->Draw(3, 0);
        }
        deferred->RSSetViewports(1, &viewport);
        deferred->PSSetShader(pixel.value, nullptr, 0);
        deferred->OMSetRenderTargets(1, &target.value, nullptr);
        deferred->PSSetShaderResources(3, 1, &pairs.value);
        deferred->Draw(3, 0);
        Com<ID3D11CommandList> commands;
        if (FAILED(deferred->FinishCommandList(FALSE, &commands.value))) { return {}; }
        immediate->ExecuteCommandList(commands.value, TRUE);
        immediate->End(completed.value);
        immediate->Flush();
        HRESULT status;
        while ((status = immediate->GetData(completed.value, nullptr, 0, D3D11_ASYNC_GETDATA_DONOTFLUSH)) == S_FALSE)
        {
            SwitchToThread();
        }
        if (status != S_OK || FAILED(device->GetDeviceRemovedReason())) { return {}; }
        image->AddRef();
        return VideoTexture(image.value);
    }
};
}

std::unique_ptr<GpuConverter> CreateGpuConverter(void *device)
{
    auto converter = std::make_unique<D3DConverter>();
    if (!converter->Initialize(static_cast<ID3D11Device *>(device))) { return {}; }
    return converter;
}

void TextureRelease::operator()(void *texture) const noexcept
{
    static_cast<ID3D11Texture2D *>(texture)->Release();
}
}
