// Encoder selection and platform options adapted from AegiNext native/export/src/encoder_backend.cpp
// and qsv_backend.cpp (dc09609d, GPL-3.0).
#include "encoding.h"
#include <algorithm>
#include <string_view>
extern "C" {
#include <libavutil/hwcontext.h>
}

namespace nv::encode
{
namespace
{
Codec TryCodec(const nv_encode_config &config, const char *name, bool software)
{
    const AVCodec *encoder = avcodec_find_encoder_by_name(name);
    Require(encoder, "Encoder not present in the FFmpeg SDK");
    Codec context(avcodec_alloc_context3(encoder));
    if (!context)
    {
        throw std::bad_alloc();
    }
    context->width = config.width;
    context->height = config.height;
    context->framerate = {config.fps_num, config.fps_den};
    context->time_base = av_inv_q(context->framerate);
    context->sample_aspect_ratio = {1, 1};
    context->max_b_frames = 0;
    context->thread_count = 4;
    context->flags |= AV_CODEC_FLAG_GLOBAL_HEADER | AV_CODEC_FLAG_FRAME_DURATION;
    context->color_range = AVCOL_RANGE_MPEG;
    context->colorspace = AVCOL_SPC_BT709;
    context->color_primaries = AVCOL_PRI_BT709;
    context->color_trc = AVCOL_TRC_BT709;
    context->chroma_sample_location = AVCHROMA_LOC_LEFT;
    context->pix_fmt = software ? AV_PIX_FMT_YUV420P : AV_PIX_FMT_NV12;
    const void *formats = nullptr;
    int count = 0;
    Check(avcodec_get_supported_config(context.get(), encoder, AV_CODEC_CONFIG_PIX_FORMAT, 0, &formats, &count),
        "Query encoder pixel formats");
    const auto *pixels = static_cast<const AVPixelFormat *>(formats);
    Require(!pixels || std::find(pixels, pixels + count, context->pix_fmt) != pixels + count,
        "Encoder does not accept the 8-bit input format");

    Dictionary options;
    const std::string_view backend(name);
    if (software)
    {
        options.Set("preset", "veryfast");
        options.Set("crf", "17");
        if (config.codec == NV_ENCODE_HEVC)
        {
            options.Set("x265-params", "pools=none:frame-threads=4:log-level=error:colorprim=1:transfer=1:colormatrix=1");
        }
    }
    else if (backend.ends_with("_videotoolbox"))
    {
        options.Set("allow_sw", "0");
        options.Set("require_sw", "0");
        context->flags |= AV_CODEC_FLAG_QSCALE;
        context->global_quality = 73 * FF_QP2LAMBDA;
    }
    else
    {
        const double rate = config.width * static_cast<double>(config.height) * av_q2d(context->framerate);
        context->bit_rate = static_cast<int64_t>(std::clamp(rate * 0.16, 500000.0, 200000000.0));
        context->rc_max_rate = context->bit_rate * 2;
        context->rc_buffer_size = static_cast<int>(context->rc_max_rate * 2);
        if (backend.ends_with("_nvenc"))
        {
            options.Set("rc", "vbr");
            options.Set("preset", "p4");
        }
        else if (backend.ends_with("_qsv"))
        {
            Dictionary device;
            device.Set("child_device_type", "d3d11va");
            Check(av_hwdevice_ctx_create(&context->hw_device_ctx, AV_HWDEVICE_TYPE_QSV, "hw_any", device.value, 0),
                "Open hardware QSV device");
            options.Set("preset", "medium");
        }
        else if (backend.ends_with("_amf"))
        {
            options.Set("quality", "balanced");
            options.Set("rc", "vbr_peak");
        }
    }
    Check(avcodec_open2(context.get(), encoder, &options.value), "Initialize encoder");
    Require(av_dict_count(options.value) == 0, "Encoder rejected one or more options");
    Require(av_cmp_q(context->time_base, AVRational{config.fps_den, config.fps_num}) == 0, "Unsupported frame rate");
    return context;
}
}

Codec OpenCodec(const nv_encode_config &config, std::string &failures)
{
    const bool hevc = config.codec == NV_ENCODE_HEVC;
    std::vector<const char *> candidates;
    if (config.mode != NV_ENCODE_CPU)
    {
#if defined(__APPLE__)
        candidates = {hevc ? "hevc_videotoolbox" : "h264_videotoolbox"};
#elif defined(_WIN32)
        candidates = {hevc ? "hevc_nvenc" : "h264_nvenc", hevc ? "hevc_qsv" : "h264_qsv",
                      hevc ? "hevc_amf" : "h264_amf"};
#else
        failures = "No hardware encoders supported on this platform";
#endif
    }
    if (config.mode != NV_ENCODE_GPU)
    {
        candidates.push_back(hevc ? "libx265" : "libx264");
    }
    for (const char *name : candidates)
    {
        try
        {
            return TryCodec(config, name, std::string_view(name).starts_with("libx"));
        }
        catch (const Error &problem)
        {
            if (!failures.empty())
            {
                failures += " / ";
            }
            failures += std::string(name) + ": " + problem.what();
        }
    }
    throw Error(NV_ENCODE_UNAVAILABLE, failures);
}
}
