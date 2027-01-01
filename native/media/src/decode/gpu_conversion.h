#pragma once

#include <memory>
#include <cstdint>
#include <future>

struct AVFrame;
struct AVBufferRef;

namespace nanovideo::media
{
struct TextureRelease
{
    void operator()(void *texture) const noexcept;
};
using VideoTexture = std::unique_ptr<void, TextureRelease>;

struct Conversion
{
    int32_t width, height, rotation, transfer;
    int32_t scale, offset, left, black;
    int32_t coefficients[4];
    int32_t expansion[4];
};
static_assert(sizeof(Conversion) == 64);

constexpr int LUT_SIDE = 65;
const uint16_t *TransferTable();

// One converter per decoder. Only the returned texture escapes the read operation.
class GpuConverter
{
public:
    virtual ~GpuConverter() = default;
#ifdef _WIN32
    virtual AVBufferRef *CreateDecoderDevice() const noexcept = 0;
#elif defined(__APPLE__)
    virtual AVFrame *CopyPlanes(const AVFrame &frame, std::shared_future<bool> &ready) = 0;
#endif
    virtual VideoTexture Convert(const AVFrame &frame, const Conversion &params) = 0;
};

std::unique_ptr<GpuConverter> CreateGpuConverter(void *device);
}
