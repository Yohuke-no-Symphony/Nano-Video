#include "nv_decode.h"
#include <algorithm>
#include <array>
#include <cmath>
#include <cstdio>
#include <cstring>
#include <memory>
#include <stdexcept>
#include <vector>

#ifdef __APPLE__
#import <Metal/Metal.h>
#else
#include <d3d11.h>
#include <dxgi1_2.h>
#endif

namespace
{
using Pixels = std::vector<uint8_t>;
using Texture = std::unique_ptr<void, decltype(&nv_decode_texture_release)>;

void Check(bool condition, const char *message)
{
    if (!condition) { throw std::runtime_error(message); }
}

#ifdef __APPLE__
struct Device
{
    id<MTLDevice> device = MTLCreateSystemDefaultDevice();
    static constexpr int BACKEND = 1;
    void *Get() const { return (__bridge void *)device; }

    Pixels Read(void *raw, int width, int height) const
    {
        const int bytes = width * height * 4;
        id<MTLTexture> texture = (__bridge id<MTLTexture>)raw;
        Check(texture.device == device && texture.width == static_cast<unsigned>(width) &&
            texture.height == static_cast<unsigned>(height) && texture.pixelFormat == MTLPixelFormatBGRA8Unorm,
            "Metal texture format, dimensions or device changed");
        id<MTLCommandQueue> queue = [device newCommandQueue];
        id<MTLCommandBuffer> command = [queue commandBuffer];
        id<MTLBuffer> buffer = [device newBufferWithLength:bytes options:MTLResourceStorageModeShared];
        id<MTLBlitCommandEncoder> encoder = [command blitCommandEncoder];
        [encoder copyFromTexture:texture sourceSlice:0 sourceLevel:0 sourceOrigin:MTLOriginMake(0, 0, 0)
            sourceSize:MTLSizeMake(width, height, 1) toBuffer:buffer destinationOffset:0
            destinationBytesPerRow:width * 4 destinationBytesPerImage:bytes];
        [encoder endEncoding];
        [command commit];
        [command waitUntilCompleted];
        Check(command.status == MTLCommandBufferStatusCompleted && buffer, "Metal texture readback failed");
        const auto *data = static_cast<const uint8_t *>(buffer.contents);
        return {data, data + bytes};
    }
};
#else
struct Release
{
    void operator()(IUnknown *value) const { value->Release(); }
};
struct Device
{
    static constexpr int BACKEND = 2;
    ID3D11Device *device = nullptr;
    ID3D11DeviceContext *context = nullptr;

    Device()
    {
        Check(SUCCEEDED(D3D11CreateDevice(nullptr, D3D_DRIVER_TYPE_HARDWARE, nullptr,
            D3D11_CREATE_DEVICE_VIDEO_SUPPORT | D3D11_CREATE_DEVICE_BGRA_SUPPORT, nullptr, 0, D3D11_SDK_VERSION,
            &device, nullptr, &context)), "No hardware D3D11 video device");
    }

    ~Device() { context->Release(); device->Release(); }
    void *Get() const { return device; }

    Pixels Read(void *raw, int width, int height) const
    {
        const int bytes = width * height * 4;
        auto *texture = static_cast<ID3D11Texture2D *>(raw);
        D3D11_TEXTURE2D_DESC desc{};
        texture->GetDesc(&desc);
        ID3D11Device *owner = nullptr;
        texture->GetDevice(&owner);
        const std::unique_ptr<ID3D11Device, Release> retain(owner);
        Check(owner == device && desc.Format == DXGI_FORMAT_B8G8R8A8_UNORM &&
            desc.Width == static_cast<UINT>(width) && desc.Height == static_cast<UINT>(height) &&
            (desc.MiscFlags & D3D11_RESOURCE_MISC_SHARED), "Unexpected D3D11 texture format, sharing or device");
        IDXGIResource1 *shared = nullptr;
        Check(SUCCEEDED(texture->QueryInterface(__uuidof(IDXGIResource1), reinterpret_cast<void **>(&shared))),
            "Missing DXGI texture resource");
        const std::unique_ptr<IDXGIResource1, Release> resource(shared);
        HANDLE handle = nullptr;
        if (desc.MiscFlags & D3D11_RESOURCE_MISC_SHARED_NTHANDLE)
        {
            Check(SUCCEEDED(shared->CreateSharedHandle(nullptr, DXGI_SHARED_RESOURCE_READ, nullptr, &handle)),
                "Cannot export NT texture handle");
            CloseHandle(handle);
        }
        else
        {
            Check(SUCCEEDED(shared->GetSharedHandle(&handle)), "Cannot export KMT texture handle");
        }
        desc.Usage = D3D11_USAGE_STAGING;
        desc.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
        desc.BindFlags = desc.MiscFlags = 0;
        ID3D11Texture2D *staging = nullptr;
        Check(SUCCEEDED(device->CreateTexture2D(&desc, nullptr, &staging)), "Create staging texture");
        const std::unique_ptr<ID3D11Texture2D, Release> copy(staging);
        context->CopyResource(staging, texture);
        D3D11_MAPPED_SUBRESOURCE view{};
        Check(SUCCEEDED(context->Map(staging, 0, D3D11_MAP_READ, 0, &view)), "Read BGRA texture");
        Pixels result(bytes);
        for (int row = 0; row < height; ++row)
        {
            std::memcpy(result.data() + row * width * 4, static_cast<uint8_t *>(view.pData) + row * view.RowPitch, width * 4);
        }
        context->Unmap(staging, 0);
        return result;
    }
};
#endif

void Compare(const Device &device, const char *path, int angle, int sourceWidth, int sourceHeight)
{
    const int width = angle % 180 ? sourceHeight : sourceWidth;
    const int height = angle % 180 ? sourceWidth : sourceHeight;
    const int bytes = width * height * 4;
    std::array<char, 1024> error{};
    void *session = nullptr;
    Check(nv_decode_create(&session, 2, error.data(), error.size()) == 0, error.data());
    std::unique_ptr<void, decltype(&nv_decode_destroy)> decoder(session, nv_decode_destroy);
    Check(nv_decode_open_device(session, path, 0, angle, device.Get(), error.data(), error.size()) == 0, error.data());
    Check(!nv_decode_has_keyframe_between(session, .5, .5), "Empty interval has a keyframe");
    if (sourceWidth >= 1920)
    {
        // The generated HD and UHD fixtures use a ten-frame GOP.
        Check(nv_decode_has_keyframe_between(session, .1, .9), "Missing indexed forward seek");
    }
    Pixels fallback(bytes, 0xab);
    int backend = 0, skipped = 0;
    double pts = 0, end = 0;
    std::vector<Texture> original;
    std::vector<Pixels> reference;
    constexpr uint64_t BUDGET = 256 * 1024 * 1024;
    std::unique_ptr<void, decltype(&nv_decode_neighbors_destroy)> cache(nv_decode_neighbors_create(BUDGET),
        nv_decode_neighbors_destroy);
    Check(cache != nullptr, "Missing source neighborhood");
    for (const auto time : {0., .3, .91, .88, .91, .07})
    {
        auto read = [&](bool texture, Pixels &buffer)
        {
            auto select = [&](double target, int seek)
            {
                void *raw = nullptr;
                int result;
                if (texture && time >= .88)
                {
                    int hit = 0;
                    result = nv_decode_window_texture_cached(session, target, seek, 0, buffer.data(), bytes,
                        width, height, &pts, &end, &backend, &skipped, error.data(), error.size(), &raw,
                        cache.get(), time, &hit);
                    // At 30 fps the .91 selection skips the frame containing .88.
                    // Fixed D3D11VA surface pools must continue to use the ordinary texture path.
                    const bool cached = time == .88 || (time == .91 && original.size() == 4);
                    Check(hit == (cached && Device::BACKEND == 1), "Unexpected GPU neighborhood selection");
                }
                else
                {
                    result = texture
                        ? nv_decode_window_texture(session, target, seek, 0, buffer.data(), bytes, width, height, &pts, &end,
                            &backend, &skipped, error.data(), error.size(), &raw)
                        : nv_decode_window(session, target, seek, 0, buffer.data(), bytes, width, height, &pts, &end,
                            &backend, &skipped, error.data(), error.size());
                }
                Texture lease(raw, nv_decode_texture_release);
                Check(result == 0, error.data());
                Check(backend == Device::BACKEND, "Unexpected hardware backend");
                Check(!texture || raw, "Hardware decode returned host pixels instead of a GPU texture");
                return lease;
            };
            auto lease = select(time, 1);
            if (pts > time)
            {
                // An open HEVC GOP can start after the requested PTS. VideoSource
                // similarly backs up and advances from an earlier keyframe.
                lease = select(0, 1);
                if (time >= end) { lease = select(time, 0); }
            }
            Check(pts <= time && time < end, "Wrong presentation interval");
            return lease;
        };
        original.emplace_back(read(true, fallback));
        Check(std::all_of(fallback.begin(), fallback.end(), [](uint8_t x) { return x == 0xab; }),
            "Hardware texture path wrote host pixels");
        auto &pixels = reference.emplace_back(bytes);
        const auto start = pts;
        read(false, pixels);
        Check(pts == start, "Hardware and ordinary frame selection diverged");
    }
    decoder.reset();
    uint64_t retained = 0, stored = 0, hits = 0;
    nv_decode_neighbors_usage(cache.get(), &retained, &stored, &hits);
    Check(!retained && hits == (Device::BACKEND == 1 ? 2u : 0u), "Retained decoder surface or missing cache hit");
    int maximum = 0;
    uint64_t total = 0;
    for (size_t n = 0; n < reference.size(); ++n)
    {
        const auto pixels = device.Read(original[n].get(), width, height);
        for (int i = 0; i < bytes; ++i)
        {
            const int difference = std::abs(pixels[i] - reference[n][i]);
            if (i % 4 == 3) { Check(difference == 0, "Alpha changed"); }
            maximum = std::max(maximum, difference);
            total += difference;
        }
    }
    const auto mean = static_cast<double>(total) / (bytes * reference.size());
    std::printf("%dx%d rotation %d max %d mean %.6f\n", width, height, angle, maximum, mean);
    Check(maximum <= 4 && mean < 0.01, "Hardware texture differs from direct hardware download");
}

#ifdef __APPLE__
void VerifyPlaneLifetime(const Device &device, const char *path, int width, int height)
{
    void *session = nullptr;
    std::array<char, 1024> error{};
    Check(nv_decode_create(&session, 2, error.data(), error.size()) == NV_DECODE_OK, error.data());
    std::unique_ptr<void, decltype(&nv_decode_destroy)> decoder(session, nv_decode_destroy);
    Check(nv_decode_open_device(session, path, 0, 0, device.Get(), error.data(), error.size()) == NV_DECODE_OK, error.data());
    Pixels scratch(width * height * 4, 0xab);
    for (uint64_t epoch = 1; epoch <= 3; ++epoch)
    {
        std::unique_ptr<void, decltype(&nv_decode_neighbors_destroy)> cache(
            nv_decode_neighbors_create(256 * 1024 * 1024), nv_decode_neighbors_destroy);
        Check(cache != nullptr, "Missing plane cache");
        auto read = [&](uint64_t generation, int expected, bool cached)
        {
            double pts, end;
            int backend, skipped, hit;
            void *raw = nullptr;
            const auto status = nv_decode_window_texture_cached(session, 0, 1, generation,
                scratch.data(), scratch.size(), width, height, &pts, &end, &backend, &skipped, error.data(),
                error.size(), &raw, cache.get(), 0, &hit);
            Texture texture(raw, nv_decode_texture_release);
            Check(status == expected && (hit != 0) == cached, "Unexpected cached generation or copy status");
            Check((raw != nullptr) == (expected == NV_DECODE_OK), "Superseded request published a texture");
            return texture;
        };
        auto original = read(epoch - 1, NV_DECODE_OK, false);
        nv_decode_set_seek_epoch(session, epoch);
        read(epoch - 1, NV_DECODE_SUPERSEDED, false);
        if (epoch == 1)
        {
            auto cached = read(epoch, NV_DECODE_OK, true);
            Check(device.Read(original.get(), width, height) == device.Read(cached.get(), width, height),
                "A newly copied cache hit changed the selected pixels");
        }
        else if (epoch == 3)
        {
            // Retire a decoder while a best-effort copy may still be in flight.
            nv_decode_cancel(session);
            decoder.reset();
            uint64_t retained, stored, hits;
            nv_decode_neighbors_usage(cache.get(), &retained, &stored, &hits);
            Check(retained == 0 && stored && !hits, "Cancelled plane copy leaked a cache entry");
        }
        // In the second iteration, evict the whole cache before the next read.
    }
}
#endif
}

int main(int argc, char **argv)
{
#ifdef __APPLE__
    @autoreleasepool
#endif
    {
        try
        {
            Check(argc == 3, "Expected a generated test movie and its dimensions");
            const Device device;
            Check(device.Get(), "Missing hardware device");
            if (std::strcmp(argv[2], "3840x2160") == 0)
            {
#ifdef __APPLE__
                VerifyPlaneLifetime(device, argv[1], 3840, 2160);
#endif
                Compare(device, argv[1], 0, 3840, 2160);
            }
            else if (std::strcmp(argv[2], "1920x1080") == 0)
            {
                Compare(device, argv[1], 0, 1920, 1080);
            }
            else
            {
#ifdef __APPLE__
                VerifyPlaneLifetime(device, argv[1], 640, 360);
#endif
                for (int angle : {0, 90, 180, 270}) { Compare(device, argv[1], angle, 640, 360); }
            }
            return 0;
        }
        catch (const std::exception &error)
        {
            std::fprintf(stderr, "%s\n", error.what());
            return 1;
        }
    }
}
