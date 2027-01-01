#include "nv_encode.h"
#include <chrono>
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <filesystem>
#include <memory>
#include <stdexcept>
#include <string>
#include <vector>
extern "C" {
#include <libavcodec/avcodec.h>
#include <libavformat/avformat.h>
#include <libswscale/swscale.h>
}
#ifdef __APPLE__
#import <Metal/Metal.h>
#else
#include <d3d11.h>
#include <d3d10.h>
#endif

namespace
{
constexpr int WIDTH = 640;
constexpr int HEIGHT = 360;
constexpr int COUNT = 24;
constexpr int PITCH = WIDTH * 4;
constexpr char INTERMEDIATE[] = "video.nut";
constexpr char OUTPUT[] = "result.mp4";

void Check(bool condition, const char *message)
{
    if (!condition)
    {
        throw std::runtime_error(message);
    }
}

bool Enabled(const char *key)
{
    const char *value = std::getenv(key);
    return value && std::string_view(value) == "1";
}

bool IntelMf()
{
    const auto *value = std::getenv("NANOVIDEO_TEST_GPU_BACKEND");
    return value && std::string_view(value) == "intel_mf";
}

// Vary both chroma axes and the order of the bars to expose premature reuse.
std::vector<uint32_t> Bars(int frame)
{
    constexpr uint32_t colors[]{0xff000000, 0xffffffff, 0xffff0000, 0xff00ff00, 0xff0000ff};
    std::vector<uint32_t> pixels(WIDTH * HEIGHT);
    for (int y = 0; y < HEIGHT; ++y)
    {
        for (int x = 0; x < WIDTH; ++x)
        {
            pixels[y * WIDTH + x] = colors[(x / (WIDTH / 5) + (y >= HEIGHT / 2 ? 2 : 0) + frame) % 5];
        }
    }
    return pixels;
}

#ifdef __APPLE__
struct Source
{
    id<MTLDevice> device = MTLCreateSystemDefaultDevice();
    id<MTLTexture> textures[2];
    const char *backend = "videotoolbox";

    Source()
    {
        Check(device != nil, "Missing Metal device");
        auto desc = [MTLTextureDescriptor texture2DDescriptorWithPixelFormat:MTLPixelFormatBGRA8Unorm
            width:WIDTH height:HEIGHT mipmapped:NO];
        desc.storageMode = MTLStorageModeShared;
        desc.usage = MTLTextureUsageShaderRead;
        for (auto &texture : textures)
        {
            texture = [device newTextureWithDescriptor:desc];
            Check(texture != nil, "Create Metal input texture");
        }
    }
    void *Device() { return (__bridge void *)device; }
    void *Upload(const std::vector<uint32_t> &pixels, int slot)
    {
        auto texture = textures[slot];
        [texture replaceRegion:MTLRegionMake2D(0, 0, WIDTH, HEIGHT) mipmapLevel:0 withBytes:pixels.data()
           bytesPerRow:PITCH];
        return (__bridge void *)texture;
    }
};
#else
struct Source
{
    ID3D11Device *device = nullptr;
    ID3D11DeviceContext *context = nullptr;
    ID3D11Texture2D *textures[2]{};
    const char *backend = Enabled("NANOVIDEO_TEST_QSV") ? "qsv" : IntelMf() ? "mf" :
        Enabled("NANOVIDEO_TEST_NVENC") ? "nvenc" : "amf";

    void Open()
    {
        const UINT vendor = Enabled("NANOVIDEO_TEST_QSV") || IntelMf() ? 0x8086 :
            Enabled("NANOVIDEO_TEST_NVENC") ? 0x10de : 0x1002;
        IDXGIFactory1 *factory = nullptr;
        Check(SUCCEEDED(CreateDXGIFactory1(__uuidof(IDXGIFactory1), reinterpret_cast<void **>(&factory))), "Create DXGI factory");
        IDXGIAdapter1 *adapter = nullptr;
        for (UINT i = 0; SUCCEEDED(factory->EnumAdapters1(i, &adapter)); ++i)
        {
            DXGI_ADAPTER_DESC1 desc{};
            if (SUCCEEDED(adapter->GetDesc1(&desc)) && desc.VendorId == vendor &&
                !(desc.Flags & DXGI_ADAPTER_FLAG_SOFTWARE))
            {
                break;
            }
            adapter->Release();
            adapter = nullptr;
        }
        factory->Release();
        Check(adapter, "Missing requested D3D11 adapter");
        HRESULT status = D3D11CreateDevice(adapter, D3D_DRIVER_TYPE_UNKNOWN, nullptr,
            D3D11_CREATE_DEVICE_BGRA_SUPPORT | D3D11_CREATE_DEVICE_VIDEO_SUPPORT, nullptr, 0,
            D3D11_SDK_VERSION, &device, nullptr, &context);
        adapter->Release();
        Check(SUCCEEDED(status), "Create D3D11 device");
        ID3D10Multithread *safety = nullptr;
        Check(SUCCEEDED(context->QueryInterface(__uuidof(ID3D10Multithread), reinterpret_cast<void **>(&safety))),
            "Query D3D11 multithread support");
        safety->SetMultithreadProtected(TRUE);
        safety->Release();
        D3D11_TEXTURE2D_DESC desc{};
        desc.Width = WIDTH;
        desc.Height = HEIGHT;
        desc.ArraySize = desc.MipLevels = desc.SampleDesc.Count = 1;
        desc.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
        desc.BindFlags = D3D11_BIND_SHADER_RESOURCE | D3D11_BIND_RENDER_TARGET;
        for (auto &texture : textures)
        {
            Check(SUCCEEDED(device->CreateTexture2D(&desc, nullptr, &texture)), "Create D3D11 input texture");
        }
    }
    ~Source()
    {
        for (auto *texture : textures)
        {
            if (texture) { texture->Release(); }
        }
        if (context) { context->Release(); }
        if (device) { device->Release(); }
    }
    void *Device() { return device; }
    void *Upload(const std::vector<uint32_t> &pixels, int slot)
    {
        auto *texture = textures[slot];
        context->UpdateSubresource(texture, 0, nullptr, pixels.data(), PITCH, 0);
        return texture;
    }
};
#endif

struct Verification
{
    AVFormatContext *input = nullptr;
    AVCodecContext *codec = nullptr;
    AVPacket *packet = av_packet_alloc();
    AVFrame *decoded = av_frame_alloc();
    SwsContext *scale = sws_getContext(WIDTH, HEIGHT, AV_PIX_FMT_BGRA, WIDTH, HEIGHT, AV_PIX_FMT_NV12,
        SWS_BICUBIC, nullptr, nullptr, nullptr);
    int count = 0;
    double squared[3]{};

    ~Verification()
    {
        sws_free_context(&scale);
        av_frame_free(&decoded);
        av_packet_free(&packet);
        avcodec_free_context(&codec);
        avformat_close_input(&input);
    }

    void Compare()
    {
        Check(decoded->width == WIDTH && decoded->height == HEIGHT && decoded->format == AV_PIX_FMT_YUV420P,
            "Unexpected decoded dimensions or pixel format");
        Check(decoded->color_range == AVCOL_RANGE_MPEG && decoded->colorspace == AVCOL_SPC_BT709 &&
            decoded->color_primaries == AVCOL_PRI_BT709 && decoded->color_trc == AVCOL_TRC_BT709,
            "Missing limited-range BT.709 metadata");
        Check(av_rescale_q(decoded->pts, input->streams[0]->time_base, AVRational{1, 60}) == count,
            "Unexpected frame timestamp");
        auto pixels = Bars(count);
        pixels.resize(pixels.size() + 16);
        const uint8_t *src[]{reinterpret_cast<const uint8_t *>(pixels.data()), nullptr, nullptr, nullptr};
        const int stride[]{PITCH, 0, 0, 0};
        std::vector<uint8_t> ref(WIDTH * HEIGHT * 3 / 2 + 64);
        uint8_t *dst[]{ref.data(), ref.data() + WIDTH * HEIGHT, nullptr, nullptr};
        const int outStride[]{WIDTH, WIDTH, 0, 0};
        Check(sws_scale(scale, src, stride, 0, HEIGHT, dst, outStride) == HEIGHT, "Convert reference bars");
        for (int plane = 0; plane < 3; ++plane)
        {
            const int step = plane == 0 ? 1 : 2;
            for (int y = 0; y < HEIGHT / step; ++y)
            {
                for (int x = 0; x < WIDTH / step; ++x)
                {
                    const int expected = dst[plane != 0][y * WIDTH + x * step + (plane == 2)];
                    const int actual = decoded->data[plane][y * decoded->linesize[plane] + x];
                    const int diff = expected - actual;
                    squared[plane] += diff * diff;
                    if (y == HEIGHT / (4 * step) && x % (WIDTH / (5 * step)) == WIDTH / (10 * step))
                    {
                        if (std::abs(diff) > 5)
                        {
                            std::fprintf(stderr, "Frame %d plane %d at %d,%d expected %d got %d\n",
                                count, plane, x, y, expected, actual);
                            throw std::runtime_error("Color bar center differs from BT.709 reference");
                        }
                    }
                }
            }
        }
        ++count;
    }

    void Decode()
    {
        Check(avcodec_send_packet(codec, packet->size > 0 ? packet : nullptr) >= 0, "Decode encoded packet");
        int status;
        while ((status = avcodec_receive_frame(codec, decoded)) == 0)
        {
            Compare();
        }
        Check(status == AVERROR(EAGAIN) || status == AVERROR_EOF, "Receive encoded picture");
    }

    void Run(int expectedCodec)
    {
        Check(packet && decoded && scale, "Allocate verification resources");
        auto matrix = sws_getCoefficients(SWS_CS_ITU709);
        Check(sws_setColorspaceDetails(scale, matrix, 1, matrix, 0, 0, 1 << 16, 1 << 16) >= 0, "BT.709 reference");
        Check(avformat_open_input(&input, OUTPUT, nullptr, nullptr) >= 0 &&
            avformat_find_stream_info(input, nullptr) >= 0 && input->nb_streams == 1, "Open encoded video");
        auto *parameters = input->streams[0]->codecpar;
        Check(parameters->codec_id == expectedCodec, "Unexpected output codec");
        auto decoder = avcodec_find_decoder(parameters->codec_id);
        codec = avcodec_alloc_context3(decoder);
        Check(decoder && codec && avcodec_parameters_to_context(codec, parameters) >= 0 &&
            avcodec_open2(codec, decoder, nullptr) >= 0, "Open software decoder");
        while (av_read_frame(input, packet) >= 0)
        {
            Decode();
            av_packet_unref(packet);
        }
        Decode();
        Check(count == COUNT, "Incomplete encoded frame count");
        for (int plane = 0; plane < 3; ++plane)
        {
            const int samples = COUNT * WIDTH * HEIGHT / (plane == 0 ? 1 : 4);
            const double psnr = 10 * std::log10(255.0 * 255.0 * samples / squared[plane]);
            std::printf("plane %d PSNR %.2f dB\n", plane, psnr);
            Check(psnr >= 35, "Encoded colors diverged from the existing BT.709 converter");
        }
    }
};

void Encode(Source &source, int codec, AVCodecID expected, const char *prefix, bool queued, bool optional = false)
{
    const auto mode = IntelMf() ? NV_ENCODE_AUTO : NV_ENCODE_GPU;
    nv_encode_config config{sizeof(config), codec, mode, WIDTH, HEIGHT, 60, 1,
        NV_ENCODE_MP4, NV_RATE_VBR, 17, 8000000, 2, 0};
    nv_encoder *raw = nullptr;
    char error[2048]{};
    const auto status = nv_encoder_create_gpu(&config, INTERMEDIATE, source.Device(), &raw, error, sizeof(error));
    if (optional && status == NV_ENCODE_UNAVAILABLE)
    {
        std::printf("Optional %s%s unavailable: %s\n", prefix, source.backend, error);
        std::filesystem::remove(INTERMEDIATE);
        return;
    }
    Check(status == NV_ENCODE_OK, error);
    std::unique_ptr<nv_encoder, decltype(&nv_encoder_destroy)> session(raw, nv_encoder_destroy);
    std::string backend = std::string(prefix) + source.backend;
    Check(nv_encoder_name(raw) == backend, "Did not use the requested hardware encoder");
    std::printf("%s %s\n", nv_encoder_name(raw), queued ? "queued" : "synchronous");
    Check(nv_encoder_first_packet_age_us(raw) == -1, "Reported a packet before encoding");
    const auto push = queued ? nv_encoder_queue_gpu : nv_encoder_push_gpu;
    for (int i = 0; i < COUNT; ++i)
    {
        auto *texture = source.Upload(Bars(i), queued ? i % 2 : 0);
        Check(push(raw, texture, i) == NV_ENCODE_OK, nv_encoder_error(raw));
        if (queued && i == 0)
        {
            Check(nv_encoder_first_packet_age_us(raw) == -1, "First conversion should still be pending");
        }
    }
    Check(nv_encoder_mux(raw, OUTPUT, nullptr) == NV_ENCODE_OK, nv_encoder_error(raw));
    Check(nv_encoder_first_packet_age_us(raw) >= 0, "Missing first packet time after drain");
    session.reset();
    Verification().Run(expected);
    if (optional) { std::printf("Optional %s verified\n", backend.c_str()); }
    std::filesystem::remove(INTERMEDIATE);
    std::filesystem::remove(OUTPUT);
}

void AbortConversion(Source &source, bool cancel)
{
    nv_encode_config config{sizeof(config), NV_ENCODE_H264, IntelMf() ? NV_ENCODE_AUTO : NV_ENCODE_GPU,
        WIDTH, HEIGHT, 60, 1, NV_ENCODE_MP4, NV_RATE_VBR, 17, 8000000, 2, 0};
    nv_encoder *raw = nullptr;
    char error[2048]{};
    Check(nv_encoder_create_gpu(&config, INTERMEDIATE, source.Device(), &raw, error, sizeof(error)) == NV_ENCODE_OK, error);
    std::unique_ptr<nv_encoder, decltype(&nv_encoder_destroy)> session(raw, nv_encoder_destroy);
    Check(nv_encoder_queue_gpu(raw, source.Upload(Bars(0), 0), 0) == NV_ENCODE_OK, nv_encoder_error(raw));
    if (cancel)
    {
        nv_encoder_cancel(raw);
        Check(nv_encoder_mux(raw, OUTPUT, nullptr) == NV_ENCODE_CANCELLED, "Cancellation should abort conversion");
    }
    else
    {
        Check(nv_encoder_queue_gpu(raw, source.Upload(Bars(1), 1), 2) == NV_ENCODE_INVALID,
            "Accepted a non-sequential queued index");
    }
    Check(nv_encoder_first_packet_age_us(raw) == -1, "Submitted an invalid or cancelled frame");
    session.reset();
    std::filesystem::remove(INTERMEDIATE);
}

int Run()
{
#ifdef __APPLE__
    if (!Enabled("NANOVIDEO_TEST_VIDEOTOOLBOX"))
#else
    if (!Enabled("NANOVIDEO_TEST_QSV") && !Enabled("NANOVIDEO_TEST_NVENC") && !Enabled("NANOVIDEO_TEST_AMF") &&
        !IntelMf())
#endif
    {
        return 77;
    }
    const auto original = std::filesystem::current_path();
    const auto run = std::chrono::steady_clock::now().time_since_epoch().count();
    const auto scratch = original / ("gpu-encode-test-" + std::to_string(run));
    if (!std::filesystem::create_directory(scratch))
    {
        return 2;
    }
    int result = 0;
    try
    {
        std::filesystem::current_path(scratch);
        Source source;
#ifdef _WIN32
        source.Open();
#endif
        AbortConversion(source, true);
        AbortConversion(source, false);
        for (bool queued : {false, true})
        {
            Encode(source, NV_ENCODE_H264, AV_CODEC_ID_H264, "h264_", queued);
            Encode(source, NV_ENCODE_HEVC, AV_CODEC_ID_HEVC, "hevc_", queued);
        }
#ifdef _WIN32
        if (Enabled("NANOVIDEO_TEST_QSV"))
        {
            Encode(source, NV_ENCODE_VP9, AV_CODEC_ID_VP9, "vp9_", true, true);
        }
        if (!IntelMf())
        {
            Encode(source, NV_ENCODE_AV1, AV_CODEC_ID_AV1, "av1_", true, true);
        }
#endif
    }
    catch (const std::exception &error)
    {
        std::fprintf(stderr, "%s\n", error.what());
        result = 1;
    }
    std::filesystem::current_path(original);
    std::filesystem::remove_all(scratch);
    return result;
}
}

int main()
{
    std::setvbuf(stdout, nullptr, _IONBF, 0);
#ifdef __APPLE__
    @autoreleasepool
    {
        return Run();
    }
#else
    return Run();
#endif
}
