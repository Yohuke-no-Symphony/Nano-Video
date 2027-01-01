#include "media_core.h"
#include <algorithm>
#include <vector>
extern "C"
{
#include <libswscale/swscale.h>
}

namespace nanovideo::media
{
namespace
{
struct FreeScale
{
    void operator()(SwsContext *context) const noexcept { sws_free_context(&context); }
};

FramePointer Grid(AVColorTransferCharacteristic transfer)
{
    FramePointer frame(av_frame_alloc());
    if (!frame) { throw std::bad_alloc(); }
    frame->format = AV_PIX_FMT_RGBA64;
    frame->width = LUT_SIDE * LUT_SIDE;
    frame->height = LUT_SIDE;
    frame->color_primaries = AVCOL_PRI_BT709;
    frame->color_trc = transfer;
    frame->colorspace = AVCOL_SPC_RGB;
    frame->color_range = AVCOL_RANGE_JPEG;
    if (av_frame_get_buffer(frame.get(), 32) < 0) { throw std::bad_alloc(); }
    return frame;
}

// Bake a synthetic identity grid once, never a source image. The installed swscale
// produces the same perceptual BT.709 to sRGB map as the ordinary BGRA conversion.
std::vector<uint16_t> BuildTable()
{
    auto input = Grid(AVCOL_TRC_BT709);
    auto output = Grid(AVCOL_TRC_IEC61966_2_1);
    for (int b = 0; b < LUT_SIDE; ++b)
    {
        auto *pixel = reinterpret_cast<uint16_t *>(input->data[0] + b * input->linesize[0]);
        for (int g = 0; g < LUT_SIDE; ++g)
        {
            for (int r = 0; r < LUT_SIDE; ++r)
            {
                for (const auto value : {r, g, b}) { *pixel++ = static_cast<uint16_t>(std::min(value << 10, 65535)); }
                *pixel++ = 65535;
            }
        }
    }
    std::unique_ptr<SwsContext, FreeScale> scaler(sws_alloc_context());
    if (!scaler) { throw std::bad_alloc(); }
    scaler->backends = SWS_BACKEND_LEGACY;
    scaler->intent = SWS_INTENT_PERCEPTUAL;
    scaler->flags = SWS_ACCURATE_RND | SWS_BITEXACT;
    scaler->scaler = SWS_SCALE_BILINEAR;
    scaler->dither = SWS_DITHER_BAYER;
    if (sws_scale_frame(scaler.get(), output.get(), input.get()) < 0) { return {}; }
    constexpr int ROW = LUT_SIDE * LUT_SIDE * 4;
    std::vector<uint16_t> data(ROW * LUT_SIDE);
    for (int b = 0; b < LUT_SIDE; ++b)
    {
        const auto *row = reinterpret_cast<const uint16_t *>(output->data[0] + b * output->linesize[0]);
        std::copy_n(row, ROW, data.data() + b * ROW);
    }
    // The last grid point is 65536, one unit beyond a 16-bit input. Probe 65535
    // and invert its 1:1023 interpolation with the preceding cell vertex.
    for (int i = 0; i < LUT_SIDE * LUT_SIDE * LUT_SIDE; ++i)
    {
        int previous = i;
        for (int stride : {1, LUT_SIDE, LUT_SIDE * LUT_SIDE})
        {
            if (i / stride % LUT_SIDE == LUT_SIDE - 1) { previous -= stride; }
        }
        if (previous == i) { continue; }
        for (int channel = 0; channel < 3; ++channel)
        {
            auto &sample = data[i * 4 + channel];
            const int value = (1024 * sample - data[previous * 4 + channel] + 1022) / 1023;
            sample = static_cast<uint16_t>(std::clamp(value, 0, 65535));
        }
    }
    return data;
}
}

const uint16_t *TransferTable()
{
    static const auto table = BuildTable();
    return table.empty() ? nullptr : table.data();
}
}
