#include "encoding.h"
#include <cstdio>
#include <filesystem>
#include <limits>
extern "C" {
#include <libavutil/imgutils.h>
}

using namespace nv::encode;

namespace nv::encode
{
int Interrupt(void *opaque)
{
    return static_cast<const std::atomic<bool> *>(opaque)->load() ? 1 : 0;
}

Output::~Output()
{
    if (format)
    {
        avio_closep(&format->pb);
        avformat_free_context(format);
    }
}

void Output::Create(const char *path, const char *container, std::atomic<bool> &cancelled)
{
    Require(path && *path, "Missing output path");
    Require(!std::filesystem::exists(std::filesystem::path(reinterpret_cast<const char8_t *>(path))),
        "Temporary output already exists");
    Check(avformat_alloc_output_context2(&format, nullptr, container, path), "Create output container");
    format->interrupt_callback = {Interrupt, &cancelled};
    format->avoid_negative_ts = AVFMT_AVOID_NEG_TS_DISABLED;
}

void Output::Begin(const char *path, AVDictionary **options)
{
    Check(avio_open2(&format->pb, path, AVIO_FLAG_WRITE, &format->interrupt_callback, nullptr), "Open output");
    Check(avformat_write_header(format, options), "Write output header");
}

void Output::Finish()
{
    Check(av_write_trailer(format), "Write trailer");
    avio_flush(format->pb);
    Check(format->pb->error, "Flush output");
    Check(avio_closep(&format->pb), "Close output");
}
}

nv_encoder::~nv_encoder()
{
    DiscardConversion();
    av_bsf_free(&colorMetadata);
    av_packet_free(&packet);
    av_frame_free(&frame);
    av_frame_free(&staging);
    sws_free_context(&scale);
}

void nv_encoder::CheckCancel() const
{
    if (cancelled.load())
    {
        throw Error(NV_ENCODE_CANCELLED, "Encoding cancelled");
    }
}

void nv_encoder::Open(const nv_encode_config &config, const char *path, void *device)
{
    Require(nv_media_check_runtime() == 0, "FFmpeg runtime mismatch");
    Require(config.codec >= NV_ENCODE_H264 && config.codec <= NV_ENCODE_PRORES_4444_XQ, "Invalid video codec");
    Require(config.mode >= NV_ENCODE_AUTO && config.mode <= NV_ENCODE_GPU, "Invalid encoding mode");
    const bool prores = config.codec >= NV_ENCODE_PRORES_4444;
    Require(config.container >= NV_ENCODE_MP4 && config.container <= NV_ENCODE_MOV, "Invalid output container");
    Require((config.container == NV_ENCODE_MOV) == prores &&
        (config.container != NV_ENCODE_MP4 || config.codec != NV_ENCODE_VP8) &&
        (config.container != NV_ENCODE_WEBM || config.codec >= NV_ENCODE_VP8), "Incompatible video codec and container");
    Require(config.alpha == 0 || (config.alpha == 1 && prores), "Alpha requires ProRes 4444");
    Require(config.rate_control >= NV_RATE_AUTO && config.rate_control <= NV_RATE_CBR &&
        (!prores || config.rate_control == NV_RATE_AUTO), "Invalid rate control for video codec");
    Require(config.speed >= 0 && config.speed <= 8, "Invalid encoding speed");
    if (config.rate_control == NV_RATE_QUALITY)
    {
        Require(config.mode != NV_ENCODE_GPU, "Constant quality requires software encoding");
        Require(config.quality >= (config.codec == NV_ENCODE_AV1 ? 1 : 0) &&
            config.quality <= (config.codec >= NV_ENCODE_VP8 ? 63 : 51), "Invalid video quality");
    }
    if (config.rate_control == NV_RATE_VBR || config.rate_control == NV_RATE_CBR ||
        (config.rate_control == NV_RATE_QUALITY && config.codec == NV_ENCODE_VP8))
    {
        Require(config.video_bitrate >= 100000 && config.video_bitrate <= 200000000, "Invalid video bitrate");
    }
    Require(config.width > 0 && config.height > 0 && config.width <= std::numeric_limits<int32_t>::max() / 4 &&
        config.width % 2 == 0 && config.height % 2 == 0, "Expected an even canvas");
    Require(config.fps_num > 0 && config.fps_den > 0, "Invalid frame rate");
    Require(!device || (config.mode != NV_ENCODE_CPU && !prores && config.rate_control != NV_RATE_QUALITY),
        "Texture input requires a hardware encoder");
    container = config.container;
    video.Create(path, "nut", cancelled);
    videoPath = path;
    codec = OpenCodec(config, fallback, device, converter);
    AVStream *stream = avformat_new_stream(video.format, nullptr);
    frame = av_frame_alloc();
    packet = av_packet_alloc();
    if (!stream || !frame || !packet)
    {
        throw std::bad_alloc();
    }
    stream->time_base = codec->time_base;
    stream->avg_frame_rate = stream->r_frame_rate = codec->framerate;
    Check(avcodec_parameters_from_context(stream->codecpar, codec.get()), "Read encoder parameters");
    if (converter)
    {
        retainFrames = std::string_view(codec->codec->name).ends_with("_mf");
        const bool vp9 = codec->codec_id == AV_CODEC_ID_VP9;
        if (vp9 || (retainFrames && codec->codec_id == AV_CODEC_ID_HEVC))
        {
            // Hardware VP9 and some HEVC MFTs emit unspecified colors in the
            // bitstream, overriding the container's BT.709 metadata on decode.
            const auto *filter = av_bsf_get_by_name(vp9 ? "vp9_metadata" : "hevc_metadata");
            Require(filter, "Missing color metadata filter");
            Check(av_bsf_alloc(filter, &colorMetadata), "Allocate color metadata filter");
            Check(avcodec_parameters_copy(colorMetadata->par_in, stream->codecpar), "Read video parameters");
            colorMetadata->time_base_in = codec->time_base;
            if (vp9)
            {
                Check(av_opt_set(colorMetadata->priv_data, "color_space", "bt709", 0), "Set VP9 matrix");
                Check(av_opt_set(colorMetadata->priv_data, "color_range", "tv", 0), "Set VP9 range");
            }
            else
            {
                for (const auto *key : {"colour_primaries", "transfer_characteristics", "matrix_coefficients"})
                {
                    Check(av_opt_set_int(colorMetadata->priv_data, key, 1, 0), key);
                }
                Check(av_opt_set_int(colorMetadata->priv_data, "video_full_range_flag", 0, 0), "Set HEVC video range");
            }
            Check(av_bsf_init(colorMetadata), "Initialize color metadata filter");
            Check(avcodec_parameters_copy(stream->codecpar, colorMetadata->par_out), "Set video parameters");
        }
        video.Begin(path, nullptr);
        return;
    }
    SetFrameProperties();
    Check(av_frame_get_buffer(frame, 0), "Allocate encoder frame");
    scale = sws_getContext(config.width, config.height, AV_PIX_FMT_BGRA, config.width, config.height,
        codec->pix_fmt, SWS_BICUBIC, nullptr, nullptr, nullptr);
    if (!scale)
    {
        throw Error(NV_ENCODE_FAILED, "Create BGRA converter");
    }
    const auto *coefficients = sws_getCoefficients(SWS_CS_ITU709);
    Check(sws_setColorspaceDetails(scale, coefficients, 1, coefficients, 0, 0, 1 << 16, 1 << 16),
        "Configure BT.709 conversion");
    video.Begin(path, nullptr);
}

void nv_encoder::SetFrameProperties()
{
    frame->width = codec->width;
    frame->height = codec->height;
    frame->format = codec->pix_fmt;
    frame->time_base = codec->time_base;
    frame->sample_aspect_ratio = codec->sample_aspect_ratio;
    frame->color_range = codec->color_range;
    frame->colorspace = codec->colorspace;
    frame->color_primaries = codec->color_primaries;
    frame->color_trc = codec->color_trc;
    frame->chroma_location = codec->chroma_sample_location;
    frame->alpha_mode = codec->alpha_mode;
}

void nv_encoder::Receive(bool draining)
{
    for (;;)
    {
        CheckCancel();
        const int status = avcodec_receive_packet(codec.get(), packet);
        if ((status == AVERROR(EAGAIN) && !draining) || (status == AVERROR_EOF && draining))
        {
            return;
        }
        Check(status, "Receive encoded frame");
        if (!written)
        {
            firstPacket = std::chrono::steady_clock::now();
        }
        if (colorMetadata)
        {
            Check(av_bsf_send_packet(colorMetadata, packet), "Set color metadata");
            Check(av_bsf_receive_packet(colorMetadata, packet), "Receive video packet");
        }
        Require(packet->pts == written, "Encoder did not preserve ordered frame timestamps");
        packet->duration = 1;
        av_packet_rescale_ts(packet, codec->time_base, video.format->streams[0]->time_base);
        packet->stream_index = 0;
        Check(av_interleaved_write_frame(video.format, packet), "Write encoded video");
        if (!inFlight.empty())
        {
            inFlight.pop_front();
        }
        ++written;
    }
}

void nv_encoder::Push(const uint8_t *pixels, uint64_t length, int32_t stride, int64_t index)
{
    Require(!converter, "Texture input session cannot accept CPU frames");
    Require(!finished && index == submitted && index < INT64_MAX, "Frame index out of order");
    const int row = codec->width * 4;
    Require(pixels && stride >= row, "Invalid BGRA stride");
    const uint64_t minimum = static_cast<uint64_t>(codec->height - 1) * stride + row;
    Require(length >= minimum, "Invalid BGRA frame");
    // libswscale may read 16 bytes beyond a plane. Managed renderers can supply tightly packed spans.
    if (length - minimum < 16)
    {
        if (!staging)
        {
            staging = av_frame_alloc();
            if (!staging)
            {
                throw std::bad_alloc();
            }
            staging->width = codec->width;
            staging->height = codec->height;
            staging->format = AV_PIX_FMT_BGRA;
            Check(av_frame_get_buffer(staging, 0), "Allocate padded BGRA frame");
        }
        av_image_copy_plane(staging->data[0], staging->linesize[0], pixels, stride, row, codec->height);
        pixels = staging->data[0];
        stride = staging->linesize[0];
    }
    Check(av_frame_make_writable(frame), "Obtain encoder buffer");
    const uint8_t *source[]{pixels, nullptr, nullptr, nullptr};
    const int strides[]{stride, 0, 0, 0};
    const int lines = sws_scale(scale, source, strides, 0, codec->height, frame->data, frame->linesize);
    Check(lines, "Convert BGRA frame");
    Require(lines == codec->height, "Incomplete BGRA conversion");
    Submit(index);
}

void nv_encoder::PushGpu(void *texture, int64_t index, bool queued)
{
    Require(converter && texture, "Missing GPU encoder or input texture");
    Require(!finished && index == submitted + pendingConversion && index < INT64_MAX, "Frame index out of order");
    FinishConversion();
    av_frame_unref(frame);
    Check(av_hwframe_get_buffer(codec->hw_frames_ctx, frame, 0), "Acquire hardware encoder frame");
    SetFrameProperties();
    converter->Convert(texture, frame);
    pendingConversion = true;
    CheckCancel();
    if (!queued)
    {
        FinishConversion();
    }
}

void nv_encoder::FinishConversion()
{
    if (pendingConversion)
    {
        pendingConversion = false;
        converter->Wait();
        CheckCancel();
        Submit(submitted);
    }
}

void nv_encoder::DiscardConversion() noexcept
{
    if (pendingConversion)
    {
        pendingConversion = false;
        try
        {
            // Keep both the borrowed texture and the destination AVFrame alive until the GPU stops.
            converter->Wait();
        }
        catch (...)
        {
            // A device failure during cleanup must not replace the original encoder error.
        }
    }
}

void nv_encoder::Submit(int64_t index)
{
    frame->pts = index;
    frame->duration = 1;
    if (retainFrames)
    {
        // Media Foundation retains the D3D11 texture, not the AVBufferRef
        // that controls FFmpeg's pool. Hold the lease until its packet arrives.
        std::unique_ptr<AVFrame, FrameDeleter> lease(av_frame_clone(frame));
        if (!lease)
        {
            throw std::bad_alloc();
        }
        inFlight.push_back(std::move(lease));
    }
    Check(avcodec_send_frame(codec.get(), frame), "Submit video frame");
    ++submitted;
    Receive(false);
}

namespace
{
void CopyError(char *target, int32_t size, const char *text)
{
    if (target && size > 0)
    {
        std::snprintf(target, static_cast<size_t>(size), "%s", text);
    }
}

template<class Action>
int32_t Guard(char *message, int32_t capacity, Action action) noexcept
{
    try
    {
        action();
        return NV_ENCODE_OK;
    }
    catch (const Error &e)
    {
        CopyError(message, capacity, e.what());
        return e.code;
    }
    catch (const std::exception &e)
    {
        CopyError(message, capacity, e.what());
    }
    catch (...)
    {
        CopyError(message, capacity, "Unknown encoding error");
    }
    return NV_ENCODE_FAILED;
}

template<class Action>
int32_t Invoke(nv_encoder *encoder, Action action) noexcept
{
    if (!encoder)
    {
        return NV_ENCODE_INVALID;
    }
    const int32_t status = Guard(encoder->error, sizeof(encoder->error), [&]()
    {
        encoder->CheckCancel();
        Require(!encoder->finished, "Encoder already finalized");
        action();
    });
    if (status != NV_ENCODE_OK)
    {
        encoder->DiscardConversion();
        encoder->finished = true;
        return encoder->cancelled.load() ? static_cast<int32_t>(NV_ENCODE_CANCELLED) : status;
    }
    return status;
}
}

static int32_t CreateEncoder(const nv_encode_config *config, const char *path, nv_encoder **encoder,
    char *error, int32_t capacity, bool gpu, void *device)
{
    if (encoder)
    {
        *encoder = nullptr;
    }
    return Guard(error, capacity, [&]()
    {
        Require(config && config->size == sizeof(nv_encode_config) && encoder, "Invalid encoder configuration");
        Require(!gpu || device, "Missing GPU encoding device");
        auto created = std::make_unique<nv_encoder>();
        created->Open(*config, path, device);
        *encoder = created.release();
    });
}

int32_t nv_encoder_create(const nv_encode_config *config, const char *path, nv_encoder **encoder,
    char *error, int32_t capacity)
{
    return CreateEncoder(config, path, encoder, error, capacity, false, nullptr);
}

int32_t nv_encoder_create_gpu(const nv_encode_config *config, const char *path, void *device,
    nv_encoder **encoder, char *error, int32_t capacity)
{
    return CreateEncoder(config, path, encoder, error, capacity, true, device);
}

const char *nv_encoder_name(const nv_encoder *encoder)
{
    return encoder ? encoder->codec->codec->name : "";
}

const char *nv_encoder_fallback(const nv_encoder *encoder)
{
    return encoder ? encoder->fallback.c_str() : "";
}

const char *nv_encoder_error(const nv_encoder *encoder)
{
    return encoder ? encoder->error : "Missing encoder";
}

int32_t nv_encoder_chapter(nv_encoder *encoder, int64_t start, int64_t end, const char *title)
{
    return Invoke(encoder, [&]()
    {
        Require(start >= 0 && end > start && title && *title &&
            (encoder->chapters.empty() || start >= encoder->chapters.back().end), "Invalid chapter");
        encoder->chapters.push_back({start, end, title});
    });
}

int32_t nv_encoder_push(nv_encoder *encoder, const uint8_t *bgra, uint64_t bytes, int32_t stride, int64_t index)
{
    return Invoke(encoder, [&]() { encoder->Push(bgra, bytes, stride, index); });
}

int32_t nv_encoder_push_gpu(nv_encoder *encoder, void *texture, int64_t index)
{
    return Invoke(encoder, [&]() { encoder->PushGpu(texture, index, false); });
}

int32_t nv_encoder_queue_gpu(nv_encoder *encoder, void *texture, int64_t index)
{
    return Invoke(encoder, [&]() { encoder->PushGpu(texture, index, true); });
}

int64_t nv_encoder_first_packet_age_us(const nv_encoder *encoder)
{
    if (!encoder || !encoder->written)
    {
        return -1;
    }
    return std::chrono::duration_cast<std::chrono::microseconds>(
        std::chrono::steady_clock::now() - encoder->firstPacket).count();
}

int32_t nv_encoder_mux(nv_encoder *encoder, const char *outputPath, const char *audioPath)
{
    return Invoke(encoder, [&]()
    {
        encoder->FinishConversion();
        Require(encoder->submitted > 0, "Cannot finalize an empty video");
        encoder->finished = true;
        Check(avcodec_send_frame(encoder->codec.get(), nullptr), "Flush video encoder");
        encoder->Receive(true);
        Require(encoder->written == encoder->submitted, "Encoder dropped frames");
        encoder->video.Finish();
        encoder->Mux(outputPath, audioPath);
    });
}

void nv_encoder_cancel(nv_encoder *encoder)
{
    if (encoder)
    {
        encoder->cancelled.store(true);
    }
}

void nv_encoder_destroy(nv_encoder *encoder)
{
    delete encoder;
}
