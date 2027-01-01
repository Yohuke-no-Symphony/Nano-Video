#include "encoding.h"
#include <d3d11.h>
#include <d3dcompiler.h>
#include <cstdlib>
#include <cstring>
extern "C" {
#include <libavutil/hwcontext_d3d11va.h>
}

namespace nv::encode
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
    ~Com()
    {
        if (value)
        {
            value->Release();
        }
    }
    T *operator->() const { return value; }
};

struct Buffer
{
    AVBufferRef *value = nullptr;
    ~Buffer() { av_buffer_unref(&value); }
};

struct Frame
{
    AVFrame *value = av_frame_alloc();
    Frame()
    {
        if (!value)
        {
            throw std::bad_alloc();
        }
    }
    ~Frame() { av_frame_free(&value); }
};

void D3D(HRESULT result, const char *operation)
{
    if (FAILED(result))
    {
        throw Error(NV_ENCODE_FAILED, std::string(operation) + " (HRESULT " + std::to_string(result) + ")");
    }
}

DXGI_ADAPTER_DESC GetAdapter(ID3D11Device *device)
{
    Com<IDXGIDevice> dxgi;
    D3D(device->QueryInterface(__uuidof(IDXGIDevice), reinterpret_cast<void **>(&dxgi.value)), "Query encoding device");
    Com<IDXGIAdapter> adapter;
    D3D(dxgi->GetAdapter(&adapter.value), "Get encoding adapter");
    DXGI_ADAPTER_DESC desc{};
    D3D(adapter->GetDesc(&desc), "Query encoding adapter");
    return desc;
}

// Render each NV12 plane independently. Simultaneous bindings of two views of
// the same resource are not portable across D3D11 video drivers.
constexpr const char *CONVERSION = R"hlsl(
Texture2D<float4> source : register(t0);
float4 vertex(uint id : SV_VertexID) : SV_Position
{
    return float4(id == 1 ? 3.0 : -1.0, id == 2 ? -3.0 : 1.0, 0.0, 1.0);
}
float luma(float3 rgb)
{
    return dot(rgb, float3(0.2126, 0.7152, 0.0722));
}
float yPlane(float4 pos : SV_Position) : SV_Target
{
    return (16.0 + 219.0 * luma(source.Load(int3(pos.xy, 0)).rgb)) / 255.0;
}
float2 uvPlane(float4 pos : SV_Position) : SV_Target
{
    const float weights[8] = { -0.0140625, -0.0421875, 0.1203125, 0.4359375,
                                 0.4359375, 0.1203125, -0.0421875, -0.0140625 };
    uint width, height;
    source.GetDimensions(width, height);
    int2 base = int2(pos.xy) * 2;
    float3 rgb = 0;
    [unroll]
    for (int i = 0; i < 8; ++i)
    {
        int row = clamp(base.y + i - 3, 0, int(height) - 1);
        float3 a = source.Load(int3(base.x, row, 0)).rgb;
        float3 b = source.Load(int3(base.x + 1, row, 0)).rgb;
        rgb += (a + b) * (weights[i] * 0.5);
    }
    float2 chroma = (rgb.br - luma(rgb)) / float2(1.8556, 1.5748);
    return (128.0 + 224.0 * chroma) / 255.0;
}
)hlsl";

void Compile(const char *entry, const char *profile, Com<ID3DBlob> &code)
{
    Com<ID3DBlob> errors;
    HRESULT status = D3DCompile(CONVERSION, std::strlen(CONVERSION), nullptr, nullptr, nullptr, entry, profile,
        D3DCOMPILE_OPTIMIZATION_LEVEL3, 0, &code.value, &errors.value);
    if (FAILED(status) && errors.value)
    {
        throw Error(NV_ENCODE_FAILED, static_cast<const char *>(errors->GetBufferPointer()));
    }
    D3D(status, "Compile D3D11 video shader");
}

struct D3DEncoder final : GpuConverter
{
    ID3D11Device *device;
    Com<ID3D11DeviceContext> immediate;
    Com<ID3D11DeviceContext> commands;
    Com<ID3D11Query> complete;
    Com<ID3D11VertexShader> vertex;
    Com<ID3D11PixelShader> luma;
    Com<ID3D11PixelShader> chroma;
    Buffer sourcePool;
    Com<ID3D11Texture2D> nv12;
    Frame mapping;

    D3DEncoder(ID3D11Device *graphics, AVCodecContext *codec, std::string_view backend) : device(graphics)
    {
        device->GetImmediateContext(&immediate.value);
        D3D(device->CreateDeferredContext(0, &commands.value), "Create video conversion context");
        D3D11_QUERY_DESC query{D3D11_QUERY_EVENT, 0};
        D3D(device->CreateQuery(&query, &complete.value), "Create video completion query");
        Com<ID3DBlob> vs, y, uv;
        Compile("vertex", "vs_5_0", vs);
        Compile("yPlane", "ps_5_0", y);
        Compile("uvPlane", "ps_5_0", uv);
        D3D(device->CreateVertexShader(vs->GetBufferPointer(), vs->GetBufferSize(), nullptr, &vertex.value),
            "Create video vertex shader");
        D3D(device->CreatePixelShader(y->GetBufferPointer(), y->GetBufferSize(), nullptr, &luma.value),
            "Create luma shader");
        D3D(device->CreatePixelShader(uv->GetBufferPointer(), uv->GetBufferSize(), nullptr, &chroma.value),
            "Create chroma shader");
        const bool qsv = backend.ends_with("_qsv");
        Buffer d3d{av_hwdevice_ctx_alloc(AV_HWDEVICE_TYPE_D3D11VA)};
        if (!d3d.value)
        {
            throw std::bad_alloc();
        }
        auto *hardware = reinterpret_cast<AVHWDeviceContext *>(d3d.value->data);
        device->AddRef();
        static_cast<AVD3D11VADeviceContext *>(hardware->hwctx)->device = device;
        Check(av_hwdevice_ctx_init(d3d.value), "Initialize the rendering device for D3D11 frames");
        sourcePool.value = av_hwframe_ctx_alloc(d3d.value);
        if (!sourcePool.value)
        {
            throw std::bad_alloc();
        }
        auto *frames = reinterpret_cast<AVHWFramesContext *>(sourcePool.value->data);
        frames->format = AV_PIX_FMT_D3D11;
        frames->sw_format = codec->sw_pix_fmt = AV_PIX_FMT_NV12;
        frames->width = qsv ? FFALIGN(codec->width, 32) : codec->width;
        frames->height = qsv ? FFALIGN(codec->height, 32) : codec->height;
        // QSV maps the fixed array by subresource. NVENC and AMF take individual
        // D3D11 textures; keep their pool dynamic so each texture has slice 0.
        frames->initial_pool_size = qsv ? 12 : 0;
        static_cast<AVD3D11VAFramesContext *>(frames->hwctx)->BindFlags =
            qsv ? D3D11_BIND_DECODER : D3D11_BIND_RENDER_TARGET;
        Check(av_hwframe_ctx_init(sourcePool.value), "Create D3D11 NV12 pool");
        if (qsv)
        {
            // D3D11 video drivers can reject arrays of renderable NV12 textures.
            // Write to one non-array target and copy to the encoder's slice with
            // the GPU. Reuse is safe after the per-submission completion query.
            D3D11_TEXTURE2D_DESC desc{};
            desc.Width = frames->width;
            desc.Height = frames->height;
            desc.ArraySize = desc.MipLevels = desc.SampleDesc.Count = 1;
            desc.Format = DXGI_FORMAT_NV12;
            desc.BindFlags = D3D11_BIND_RENDER_TARGET;
            D3D(device->CreateTexture2D(&desc, nullptr, &nv12.value), "Create QSV NV12 conversion target");
            codec->pix_fmt = AV_PIX_FMT_QSV;
            BindIntelSession(device, GetAdapter(device).DeviceId, codec);
            Check(av_hwframe_ctx_create_derived(&codec->hw_frames_ctx, AV_PIX_FMT_QSV, codec->hw_device_ctx,
                sourcePool.value, AV_HWFRAME_MAP_DIRECT | AV_HWFRAME_MAP_READ), "Derive QSV hardware surfaces");
        }
        else
        {
            codec->pix_fmt = AV_PIX_FMT_D3D11;
            codec->hw_device_ctx = av_buffer_ref(d3d.value);
            codec->hw_frames_ctx = av_buffer_ref(sourcePool.value);
            if (!codec->hw_device_ctx || !codec->hw_frames_ctx)
            {
                throw std::bad_alloc();
            }
        }

        Frame probe;
        Check(av_hwframe_get_buffer(codec->hw_frames_ctx, probe.value, 0), "Probe D3D11 encoding surface");
        Com<ID3D11RenderTargetView> yView, uvView;
        Frame destination;
        auto *target = Resolve(probe.value, destination.value);
        Planes(target, yView, uvView);
    }

    ID3D11Texture2D *Resolve(AVFrame *frame, AVFrame *destination)
    {
        if (frame->format == AV_PIX_FMT_QSV)
        {
            // Undo the derived mapping to find this exact mfxFrameSurface1's
            // texture and array slice. This never maps into system memory.
            destination->format = AV_PIX_FMT_D3D11;
            destination->hw_frames_ctx = av_buffer_ref(sourcePool.value);
            if (!destination->hw_frames_ctx)
            {
                throw std::bad_alloc();
            }
            Check(av_hwframe_map(destination, frame, AV_HWFRAME_MAP_DIRECT | AV_HWFRAME_MAP_WRITE),
                "Resolve QSV surface to the source texture");
            Require(destination->format == AV_PIX_FMT_D3D11 && destination->data[0], "Expected a QSV D3D11 frame");
            return nv12.value;
        }
        Require(frame->format == AV_PIX_FMT_D3D11 && frame->data[0], "Expected a D3D11 hardware frame");
        return reinterpret_cast<ID3D11Texture2D *>(frame->data[0]);
    }

    void Planes(ID3D11Texture2D *texture, Com<ID3D11RenderTargetView> &y, Com<ID3D11RenderTargetView> &uv)
    {
        D3D11_TEXTURE2D_DESC desc{};
        texture->GetDesc(&desc);
        Require(desc.Format == DXGI_FORMAT_NV12 && desc.ArraySize == 1, "Expected a single NV12 conversion target");
        D3D11_RENDER_TARGET_VIEW_DESC view{};
        view.ViewDimension = D3D11_RTV_DIMENSION_TEXTURE2D;
        view.Format = DXGI_FORMAT_R8_UNORM;
        D3D(device->CreateRenderTargetView(texture, &view, &y.value), "Create NV12 luma view");
        view.Format = DXGI_FORMAT_R8G8_UNORM;
        D3D(device->CreateRenderTargetView(texture, &view, &uv.value), "Create NV12 chroma view");
    }

    void Draw(ID3D11RenderTargetView *target, ID3D11PixelShader *shader, int width, int height)
    {
        D3D11_VIEWPORT viewport{0, 0, static_cast<float>(width), static_cast<float>(height), 0, 1};
        commands->RSSetViewports(1, &viewport);
        commands->OMSetRenderTargets(1, &target, nullptr);
        commands->PSSetShader(shader, nullptr, 0);
        commands->Draw(3, 0);
    }

    void Convert(void *texture, AVFrame *frame) override
    {
        auto *source = static_cast<ID3D11Texture2D *>(texture);
        Com<ID3D11Device> owner;
        source->GetDevice(&owner.value);
        D3D11_TEXTURE2D_DESC desc{};
        source->GetDesc(&desc);
        Require(owner.value == device && desc.Format == DXGI_FORMAT_B8G8R8A8_UNORM && desc.SampleDesc.Count == 1 &&
            desc.ArraySize == 1 && desc.Width == static_cast<UINT>(frame->width) &&
            desc.Height == static_cast<UINT>(frame->height) && (desc.BindFlags & D3D11_BIND_SHADER_RESOURCE),
            "Expected a readable BGRA8 D3D11 texture matching the encoding device and dimensions");
        Com<ID3D11ShaderResourceView> input;
        D3D(device->CreateShaderResourceView(source, nullptr, &input.value), "Create video input view");
        Com<ID3D11RenderTargetView> y, uv;
        Planes(Resolve(frame, mapping.value), y, uv);
        commands->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
        commands->VSSetShader(vertex.value, nullptr, 0);
        commands->PSSetShaderResources(0, 1, &input.value);
        Draw(y.value, luma.value, frame->width, frame->height);
        Draw(uv.value, chroma.value, frame->width / 2, frame->height / 2);
        if (nv12.value)
        {
            commands->OMSetRenderTargets(0, nullptr, nullptr);
            auto *array = reinterpret_cast<ID3D11Texture2D *>(mapping.value->data[0]);
            const auto slice = static_cast<UINT>(reinterpret_cast<uintptr_t>(mapping.value->data[1]));
            commands->CopySubresourceRegion(array, slice, 0, 0, 0, nv12.value, 0, nullptr);
        }
        Com<ID3D11CommandList> work;
        D3D(commands->FinishCommandList(FALSE, &work.value), "Record NV12 conversion");
        immediate->ExecuteCommandList(work.value, TRUE);
        immediate->End(complete.value);
        immediate->Flush();
    }

    void Wait() override
    {
        HRESULT status;
        while ((status = immediate->GetData(complete.value, nullptr, 0, D3D11_ASYNC_GETDATA_DONOTFLUSH)) == S_FALSE)
        {
            D3D(device->GetDeviceRemovedReason(), "D3D11 encoder device lost");
            SwitchToThread();
        }
        D3D(status, "Wait for NV12 conversion");
        av_frame_unref(mapping.value);
    }
};
}

void FilterGpuEncoders(void *device, std::vector<const char *> &candidates)
{
    const auto vendor = GetAdapter(static_cast<ID3D11Device *>(device)).VendorId;
    const auto *requested = std::getenv("NANOVIDEO_TEST_GPU_BACKEND");
    const std::string_view test = requested ? requested : "";
    std::erase_if(candidates, [=](std::string_view backend)
    {
        if (vendor == 0x8086)
        {
            return !(backend.ends_with("_qsv") && test != "intel_mf") &&
                !(backend.ends_with("_mf") && test != "qsv");
        }
        return !(vendor == 0x10de && backend.ends_with("_nvenc")) &&
            !(vendor == 0x1002 && backend.ends_with("_amf"));
    });
}

std::unique_ptr<GpuConverter> CreateGpuConverter(void *device, AVCodecContext *codec, std::string_view backend)
{
    return std::make_unique<D3DEncoder>(static_cast<ID3D11Device *>(device), codec, backend);
}
}
