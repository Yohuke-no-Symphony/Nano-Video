// Encoder selection and platform options adapted from AegiNext native/export/src/encoder_backend.cpp
// and qsv_backend.cpp (01b30363, GPL-3.0).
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
constexpr const char *SOFTWARE[]{"libx264", "libx265", "libvpx", "libvpx-vp9", "libsvtav1", "prores_ks", "prores_ks"};
constexpr const char *PRESETS[]{"ultrafast", "superfast", "veryfast", "faster", "fast", "medium", "slow", "slower", "veryslow"};
constexpr int SVT_PRESETS[]{9, 9, 8, 8, 7, 6, 4, 2, 0};

void ConfigureBitrate(AVCodecContext *context, int64_t bitrate, bool cbr, bool svt)
{
    context->bit_rate = bitrate;
    context->rc_min_rate = cbr ? bitrate : 0;
    context->rc_max_rate = svt ? 0 : bitrate * (cbr ? 1 : 2);
    context->rc_buffer_size = static_cast<int>((svt ? bitrate : context->rc_max_rate) * 2);
}

void SoftwareOptions(const nv_encode_config &config, AVCodecContext *context, Dictionary &options)
{
    if (config.codec >= NV_ENCODE_PRORES_4444)
    {
        options.Set("profile", config.codec == NV_ENCODE_PRORES_4444 ? "4444" : "4444xq");
        options.Set("alpha_bits", config.alpha ? "16" : "0");
        return;
    }
    const bool quality = config.rate_control == NV_RATE_AUTO || config.rate_control == NV_RATE_QUALITY;
    const bool cbr = config.rate_control == NV_RATE_CBR;
    if (quality)
    {
        const int level = config.rate_control == NV_RATE_AUTO ?
            (config.codec <= NV_ENCODE_HEVC ? 17 : 32) : config.quality;
        if (config.codec == NV_ENCODE_VP8)
        {
            // VP8 CQ uses a target bitrate in addition to the quality value.
            context->bit_rate = config.rate_control == NV_RATE_AUTO ? 8000000 : config.video_bitrate / 1000 * 1000;
        }
        else
        {
            context->bit_rate = 0;
        }
        options.Set("crf", std::to_string(level).c_str());
        if (config.codec == NV_ENCODE_VP9 && level == 0)
        {
            options.Set("lossless", "1");
        }
    }
    if (config.codec == NV_ENCODE_VP8 || config.codec == NV_ENCODE_VP9)
    {
        options.Set("deadline", "good");
        options.Set("cpu-used", std::to_string(8 - config.speed).c_str());
        options.Set("auto-alt-ref", "0");
        context->qmin = 0;
        context->qmax = 63;
        if (config.codec == NV_ENCODE_VP9)
        {
            options.Set("row-mt", "1");
        }
    }
    else if (config.codec == NV_ENCODE_AV1)
    {
        context->qmin = 1;
        context->qmax = 63;
        context->err_recognition |= AV_EF_EXPLODE;
        options.Set("preset", std::to_string(SVT_PRESETS[config.speed]).c_str());
        options.Set("svtav1-params", quality ? "lp=4:rc=0" : cbr ? "lp=4:rc=2:pred-struct=1" : "lp=4:rc=1");
    }
    else
    {
        options.Set("preset", PRESETS[config.speed]);
        if (config.codec == NV_ENCODE_H264 && cbr)
        {
            options.Set("x264-params", "filler=1");
        }
        if (config.codec == NV_ENCODE_HEVC)
        {
            std::string params = "pools=none:frame-threads=4:log-level=error:colorprim=1:transfer=1:colormatrix=1";
            if (config.rate_control == NV_RATE_QUALITY && config.quality == 0)
            {
                params += ":lossless=1";
            }
            else if (cbr)
            {
                params += ":strict-cbr=1";
            }
            options.Set("x265-params", params.c_str());
        }
    }
}

void HardwareOptions(const nv_encode_config &config, AVCodecContext *context, Dictionary &options, std::string_view backend)
{
    const bool automatic = config.rate_control == NV_RATE_AUTO;
    const bool cbr = config.rate_control == NV_RATE_CBR;
    const int speed = config.speed;
    if (backend.ends_with("_videotoolbox"))
    {
        options.Set("allow_sw", "0");
        options.Set("require_sw", "0");
        if (automatic)
        {
            context->flags |= AV_CODEC_FLAG_QSCALE;
            context->global_quality = 73 * FF_QP2LAMBDA;
        }
        else
        {
            options.Set("constant_bit_rate", cbr ? "1" : "0");
            options.Set("prio_speed", speed < 5 ? "1" : "0");
        }
        return;
    }
    if (automatic)
    {
        const double rate = config.width * static_cast<double>(config.height) * av_q2d(context->framerate);
        ConfigureBitrate(context, static_cast<int64_t>(std::clamp(rate * 0.16, 500000.0, 200000000.0)), false, false);
    }
    if (backend.ends_with("_nvenc"))
    {
        options.Set("rc", cbr ? "cbr" : "vbr");
        options.Set("preset", speed < 5 ? "p3" : speed > 5 ? "p5" : "p4");
    }
    else if (backend.ends_with("_qsv"))
    {
        if (!context->hw_frames_ctx)
        {
            Dictionary device;
            device.Set("child_device_type", "d3d11va");
            const auto result = av_hwdevice_ctx_create(&context->hw_device_ctx, AV_HWDEVICE_TYPE_QSV, "hw_any", device.value, 0);
#ifdef _WIN32
            if (result < 0)
            {
                OpenIntelUploadSession(context);
            }
#else
            Check(result, "Open hardware QSV device");
#endif
        }
        options.Set("preset", speed < 5 ? "fast" : speed > 5 ? "slow" : "medium");
        for (const auto *key : {"look_ahead", "vcm", "low_delay_brc"})
        {
            if (av_opt_find(context->priv_data, key, nullptr, 0, 0))
            {
                options.Set(key, "0");
            }
        }
    }
    else if (backend.ends_with("_amf"))
    {
        options.Set("quality", speed < 5 ? "speed" : speed > 5 ? "quality" : "balanced");
        options.Set("rc", cbr ? "cbr" : "vbr_peak");
    }
    else if (backend.ends_with("_mf"))
    {
        options.Set("hw_encoding", "1");
        options.Set("rate_control", cbr ? "cbr" : "pc_vbr");
    }
}

Codec TryCodec(const nv_encode_config &config, const char *name, bool software, void *device,
    std::unique_ptr<GpuConverter> &converter)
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
    auto candidate = device ? CreateGpuConverter(device, context.get(), name) : nullptr;
    if (config.codec >= NV_ENCODE_PRORES_4444)
    {
        context->pix_fmt = config.alpha ? AV_PIX_FMT_YUVA444P10LE : AV_PIX_FMT_YUV444P10LE;
        context->alpha_mode = config.alpha ? AVALPHA_MODE_STRAIGHT : AVALPHA_MODE_UNSPECIFIED;
    }
    const void *formats = nullptr;
    int count = 0;
    Check(avcodec_get_supported_config(context.get(), encoder, AV_CODEC_CONFIG_PIX_FORMAT, 0, &formats, &count),
        "Query encoder pixel formats");
    const auto *pixels = static_cast<const AVPixelFormat *>(formats);
    Require(!pixels || std::find(pixels, pixels + count, context->pix_fmt) != pixels + count,
        "Encoder does not accept the requested input format");

    Dictionary options;
    if (config.rate_control == NV_RATE_VBR || config.rate_control == NV_RATE_CBR)
    {
        ConfigureBitrate(context.get(), config.video_bitrate / 1000 * 1000, config.rate_control == NV_RATE_CBR,
            software && config.codec == NV_ENCODE_AV1);
    }
    if (software)
    {
        SoftwareOptions(config, context.get(), options);
    }
    else
    {
        HardwareOptions(config, context.get(), options, name);
    }
    const auto bitrate = context->bit_rate;
    const auto maximum = context->rc_max_rate;
    const auto minimum = context->rc_min_rate;
    const auto buffer = context->rc_buffer_size;
    Check(avcodec_open2(context.get(), encoder, &options.value), "Initialize encoder");
    Require(av_dict_count(options.value) == 0, "Encoder rejected one or more options");
    Require(av_cmp_q(context->time_base, AVRational{config.fps_den, config.fps_num}) == 0, "Unsupported frame rate");
    if (config.rate_control != NV_RATE_AUTO)
    {
        Require(context->bit_rate == bitrate, "Encoder did not preserve target bitrate");
        if (config.rate_control == NV_RATE_QUALITY)
        {
            double quality = -1;
            Require(av_opt_get_double(context->priv_data, "crf", 0, &quality) >= 0 && quality == config.quality,
                "Encoder did not preserve requested quality");
        }
        else
        {
            Require(context->rc_max_rate == maximum && context->rc_min_rate == minimum && context->rc_buffer_size == buffer,
                "Encoder did not preserve bitrate control parameters");
        }
    }
    converter = std::move(candidate);
    return context;
}
}

Codec OpenCodec(const nv_encode_config &config, std::string &failures, void *device,
    std::unique_ptr<GpuConverter> &converter)
{
    std::vector<const char *> candidates;
    if (config.mode != NV_ENCODE_CPU && config.rate_control != NV_RATE_QUALITY)
    {
#if defined(__APPLE__)
        if (config.codec == NV_ENCODE_H264 || config.codec == NV_ENCODE_HEVC)
        {
            candidates = {config.codec == NV_ENCODE_H264 ? "h264_videotoolbox" : "hevc_videotoolbox"};
        }
#elif defined(_WIN32)
        switch (config.codec)
        {
            case NV_ENCODE_H264: candidates = {"h264_nvenc", "h264_qsv", "h264_amf"}; break;
            case NV_ENCODE_HEVC: candidates = {"hevc_nvenc", "hevc_qsv", "hevc_amf"}; break;
            case NV_ENCODE_VP9: candidates = {"vp9_qsv"}; break;
            case NV_ENCODE_AV1: candidates = {"av1_nvenc", "av1_qsv", "av1_amf"}; break;
        }
        if (device && config.mode == NV_ENCODE_AUTO &&
            (config.codec == NV_ENCODE_H264 || config.codec == NV_ENCODE_HEVC))
        {
            // The Intel hardware MFT accepts direct D3D11 input even when the
            // oneVPL dispatcher cannot match this adapter to a QSV session.
            candidates.push_back(config.codec == NV_ENCODE_H264 ? "h264_mf" : "hevc_mf");
        }
        if (device)
        {
            FilterGpuEncoders(device, candidates);
        }
#endif
        if (candidates.empty() && (config.mode == NV_ENCODE_GPU || device))
        {
            throw Error(NV_ENCODE_UNAVAILABLE, "No hardware encoders supported for this codec on this platform");
        }
    }
    if (!device && config.mode != NV_ENCODE_GPU)
    {
        candidates.push_back(SOFTWARE[config.codec]);
    }
    for (const char *name : candidates)
    {
        try
        {
            return TryCodec(config, name, std::string_view(name) == SOFTWARE[config.codec], device, converter);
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
