#include "nv_decode.h"
#include "color_resolution.h"
#include "frame_neighborhood.h"
#include <algorithm>
#include <chrono>
#include <cmath>
#include <cstdio>
#include <cstring>
#include <limits>

extern "C"
{
#include <libavutil/cpu.h>
#include <libswscale/swscale.h>
}

namespace
{
using namespace nanovideo::media;
using Neighborhood = std::shared_ptr<FrameNeighborhood>;

void require(bool condition, const char *message)
{
    if (!condition) { throw CoreError(ErrorCode::InvalidArgument, message); }
}

void report(char *message, uint32_t capacity, const char *detail)
{
    if (message && capacity) { std::snprintf(message, capacity, "%s", detail); }
}

template<class Function>
int boundary(char *message, uint32_t capacity, const DecoderSessionInfo *info, Function operation) noexcept
{
    report(message, capacity, "");
    try { return operation(); }
    catch (const CoreError &e)
    {
        if (info && message && capacity)
        { std::snprintf(message, capacity, "%s: %s", BackendName(info->activeBackend), e.what()); }
        else { report(message, capacity, e.what()); }
        return static_cast<int>(e.Code());
    }
    catch (const std::exception &e) { report(message, capacity, e.what()); }
    catch (...) { report(message, capacity, "Unexpected video decoder failure"); }
    return static_cast<int>(ErrorCode::NativeFailure);
}

struct VideoReader
{
    explicit VideoReader(int mode) : session({static_cast<DecodeMode>(mode)}) {}
    ~VideoReader() { sws_free_context(&scaler); }

    DecoderSession session;
    int rotation = 0;
    int64_t origin = 0;
    uint64_t seekNs = 0, codecNs = 0, conversionNs = 0;
    SwsContext *scaler = nullptr;
    FramePointer converted;

    FramePointer read(double seconds, int *skipped, std::optional<uint64_t> epoch)
    {
        if (seconds == -1) { return session.ReadFrame(); }
        const auto base = session.StreamTimeBase();
        auto ticks = std::floor(seconds * base.den / base.num + 1e-9);
        if (skipped)
        {
            // The caller already supplied its inclusive PTS bound. Compare in
            // the same units as the output so that even one ULP before a cut
            // cannot discard the frame that still covers the requested time.
            if (ticks * base.num / base.den > seconds) { --ticks; }
            else if ((ticks + 1) * base.num / base.den <= seconds) { ++ticks; }
        }
        require(ticks < static_cast<double>(INT64_MAX) && origin <= INT64_MAX - static_cast<int64_t>(ticks),
            "Seek position exceeds the video time base");
        const auto timestamp = origin + static_cast<int64_t>(ticks);
        if (skipped)
        {
            bool gap = false;
            auto frame = session.ReadForward(timestamp, gap, epoch);
            *skipped = gap ? 1 : 0;
            return frame;
        }
        session.Seek(timestamp);
        return epoch ? session.ReadFrameForSeek(timestamp, *epoch) : session.ReadFrameForSeek(timestamp);
    }

    void convert(AVFrame *source, uint8_t *pixels, int width, int height)
    {
        const auto transposed = rotation == 90 || rotation == 270;
        const auto inputWidth = transposed ? height : width;
        const auto inputHeight = transposed ? width : height;
        if (av_frame_apply_cropping(source, AV_FRAME_CROP_UNALIGNED) < 0 ||
            inputWidth != source->width || inputHeight != source->height)
        { throw CoreError(ErrorCode::Unsupported, "Decoded dimensions differ from the probed video"); }
        ApplyColor(source, ResolveColor(source, session.ColorContext()));
        if (!converted)
        {
            scaler = sws_alloc_context();
            converted.reset(av_frame_alloc());
            if (!scaler || !converted) { throw std::bad_alloc(); }
            // Keep the bit-exact conversion graph intact. Let swscale schedule its own
            // slices, limiting workers on small frames where dispatch dominates.
            constexpr int64_t PIXELS_PER_WORKER = 128 * 128;
            const auto workers = 1 + (static_cast<int64_t>(inputWidth) * inputHeight - 1) / PIXELS_PER_WORKER;
            scaler->threads = workers < av_cpu_count() ? static_cast<int>(workers) : 0;
            scaler->backends = SWS_BACKEND_LEGACY;
            scaler->intent = SWS_INTENT_PERCEPTUAL;
            scaler->flags = SWS_ACCURATE_RND | SWS_BITEXACT;
            scaler->scaler = SWS_SCALE_BILINEAR;
            scaler->dither = SWS_DITHER_BAYER;
            converted->width = inputWidth;
            converted->height = inputHeight;
            converted->format = AV_PIX_FMT_BGRA;
            converted->color_range = AVCOL_RANGE_JPEG;
            converted->colorspace = AVCOL_SPC_RGB;
            converted->color_primaries = AVCOL_PRI_BT709;
            converted->color_trc = AVCOL_TRC_IEC61966_2_1;
            if (av_frame_get_buffer(converted.get(), 32) < 0) { throw std::bad_alloc(); }
        }
        converted->alpha_mode = source->alpha_mode;
        if (av_frame_make_writable(converted.get()) < 0 ||
            sws_scale_frame(scaler, converted.get(), source) < 0)
        { throw CoreError(ErrorCode::Decode, "Cannot convert the decoded frame to BGRA"); }

        const bool premultiplied = source->alpha_mode == AVALPHA_MODE_PREMULTIPLIED;
        for (int y = 0; y < inputHeight; ++y)
        {
            const auto *row = converted->data[0] + static_cast<int64_t>(y) * converted->linesize[0];
            if (rotation == 0 && !premultiplied)
            {
                std::memcpy(pixels + static_cast<size_t>(y) * width * 4, row, static_cast<size_t>(width) * 4);
                continue;
            }
            for (int x = 0; x < inputWidth; ++x)
            {
                int ox = x, oy = y;
                switch (rotation)
                {
                    case 90: ox = y; oy = height - 1 - x; break;
                    case 180: ox = width - 1 - x; oy = height - 1 - y; break;
                    case 270: ox = width - 1 - y; oy = x; break;
                }
                auto *out = pixels + (static_cast<size_t>(oy) * width + ox) * 4;
                std::memcpy(out, row + static_cast<size_t>(x) * 4, 4);
                if (premultiplied && out[3] != 255)
                {
                    const auto alpha = out[3];
                    for (int i = 0; i < 3; ++i)
                    { out[i] = alpha ? static_cast<uint8_t>(std::min(255, (out[i] * 255 + alpha / 2) / alpha)) : 0; }
                }
            }
        }
    }
};
}

int nv_decode_prepare_transfer(void)
{
    return boundary(nullptr, 0, nullptr, []()
    {
        nanovideo::media::ValidateBackend();
        return nanovideo::media::TransferTable() ? NV_DECODE_OK : static_cast<int>(ErrorCode::Unsupported);
    });
}

int nv_decode_create(void **session, int mode, char *error, uint32_t capacity)
{
    return boundary(error, capacity, nullptr, [&]
    {
        require(session, "Missing decoder destination");
        *session = nullptr;
        *session = new VideoReader(mode);
        return NV_DECODE_OK;
    });
}

int nv_decode_open(void *session, const char *path, int stream, int rotation, char *error, uint32_t capacity)
{
    return nv_decode_open_device(session, path, stream, rotation, nullptr, error, capacity);
}

int nv_decode_open_device(void *session, const char *path, int stream, int rotation, void *device,
    char *error, uint32_t capacity)
{
    return boundary(error, capacity, session ? &static_cast<VideoReader *>(session)->session.Info() : nullptr, [&]
    {
        require(session && path && rotation >= 0 && rotation < 360 && rotation % 90 == 0,
            "Missing source or unsupported video rotation");
        auto &reader = *static_cast<VideoReader *>(session);
        reader.session.Open(path, stream, device);
        reader.rotation = rotation;
        const auto start = reader.session.SourceStream()->start_time;
        reader.origin = start == AV_NOPTS_VALUE ? 0 : start;
        return NV_DECODE_OK;
    });
}

static double indexed_keyframe(VideoReader &reader, double through)
{
    if (through < 0 || !std::isfinite(through)) { return -1; }
    try
    {
        const auto base = reader.session.StreamTimeBase();
        const auto ticks = std::floor(through * base.den / base.num);
        if (!(ticks >= 0 && ticks < static_cast<double>(INT64_MAX)) ||
            reader.origin > INT64_MAX - static_cast<int64_t>(ticks)) { return -1; }
        const auto *entry = avformat_index_get_entry_from_timestamp(reader.session.SourceStream(),
            reader.origin + static_cast<int64_t>(ticks), AVSEEK_FLAG_BACKWARD);
        if (!entry || !(entry->flags & AVINDEX_KEYFRAME) || (entry->flags & AVINDEX_DISCARD_FRAME)) { return -1; }
        const auto time = (static_cast<double>(entry->timestamp) - reader.origin) * base.num / base.den;
        return time >= 0 && time <= through ? time : -1;
    }
    catch (...) { return -1; }
}

int nv_decode_has_keyframe_between(void *session, double after, double through)
{
    return session && after >= 0 && after < through && indexed_keyframe(*static_cast<VideoReader *>(session), through) > after;
}

int nv_decode_last_timing(void *session, double target, uint64_t *seek_ns, uint64_t *codec_ns,
    uint64_t *conversion_ns, double *keyframe)
{
    if (!session || !seek_ns || !codec_ns || !conversion_ns || !keyframe) { return 0; }
    auto &reader = *static_cast<VideoReader *>(session);
    *seek_ns = reader.seekNs;
    *codec_ns = reader.codecNs;
    *conversion_ns = reader.conversionNs;
    *keyframe = indexed_keyframe(reader, target);
    return 1;
}

static int read_frame(void *session, double seek_seconds, uint8_t *pixels, uint32_t length,
    int width, int height, double *seconds, int *backend, int *skipped, char *message, uint32_t capacity,
    double *end_seconds = nullptr, std::optional<uint64_t> epoch = std::nullopt,
    const Neighborhood &cache = {}, double upper_bound = 0, int *hit = nullptr, void **texture = nullptr)
{
    return boundary(message, capacity, session ? &static_cast<VideoReader *>(session)->session.Info() : nullptr, [&]
    {
        require(session && pixels && seconds && backend && width > 0 && height > 0 &&
            static_cast<uint64_t>(width) * height * 4 <= length && std::isfinite(seek_seconds) &&
            ((!skipped && seek_seconds == -1) || seek_seconds >= 0), "Invalid read arguments or undersized BGRA buffer");
        auto &reader = *static_cast<VideoReader *>(session);
        const auto &info = reader.session.Info();
        const auto seekStart = info.seekNanoseconds;
        const auto codecStart = info.decodeNanoseconds;
        const auto conversionStart = info.downloadNanoseconds;
        reader.session.RequestTexture(texture ? width : 0, texture ? height : 0, reader.rotation);
        reader.session.SelectNeighborhood(cache, upper_bound, reader.origin);
        FramePointer frame;
        if (cache)
        {
            frame = reader.session.TakeNeighbor(upper_bound, epoch, *seconds, *end_seconds);
            *hit = frame ? 1 : 0;
        }
        if (!frame)
        {
            frame = reader.read(seek_seconds, skipped, epoch);
            if (!frame) { return NV_DECODE_EOF; }
            *seconds = reader.session.DisplaySeconds(reader.session.OutputDisplayTiming(), reader.origin);
            if (end_seconds)
            {
                const auto next = reader.session.PendingDisplayTiming();
                *end_seconds = next.value == AV_NOPTS_VALUE ? std::numeric_limits<double>::infinity()
                    : reader.session.DisplaySeconds(next, reader.origin);
            }
        }
        auto image = reader.session.TakeTexture();
        reader.seekNs = info.seekNanoseconds - seekStart;
        reader.codecNs = info.decodeNanoseconds - codecStart;
        reader.conversionNs = info.downloadNanoseconds - conversionStart;
        if (!image)
        {
            const auto started = std::chrono::steady_clock::now();
            reader.convert(frame.get(), pixels, width, height);
            reader.conversionNs += std::chrono::duration_cast<std::chrono::nanoseconds>(
                std::chrono::steady_clock::now() - started).count();
        }
        *backend = static_cast<int>(info.activeBackend);
        if (!info.fallbackReason.empty()) { report(message, capacity, info.fallbackReason.c_str()); }
        if (texture) { *texture = image.release(); }
        return NV_DECODE_OK;
    });
}

int nv_decode_read(void *session, double seek_seconds, uint8_t *pixels, uint32_t length,
    int width, int height, double *seconds, int *backend, char *message, uint32_t capacity)
{
    return read_frame(session, seek_seconds, pixels, length, width, height, seconds, backend, nullptr, message, capacity);
}

int nv_decode_forward(void *session, double target_seconds, uint8_t *pixels, uint32_t length,
    int width, int height, double *seconds, int *backend, int *skipped, char *message, uint32_t capacity)
{
    if (!skipped)
    {
        report(message, capacity, "Missing skipped-frame flag");
        return NV_DECODE_INVALID;
    }
    *skipped = 0;
    return read_frame(session, target_seconds, pixels, length, width, height, seconds, backend, skipped, message, capacity);
}

int nv_decode_window(void *session, double target_seconds, int seek, uint64_t epoch,
    uint8_t *pixels, uint32_t length, int width, int height, double *seconds, double *end_seconds,
    int *backend, int *skipped, char *message, uint32_t capacity)
{
    return nv_decode_window_cached(session, target_seconds, seek, epoch, pixels, length, width, height, seconds,
        end_seconds, backend, skipped, message, capacity, nullptr, target_seconds, nullptr);
}

int nv_decode_window_texture(void *session, double target_seconds, int seek, uint64_t epoch,
    uint8_t *pixels, uint32_t length, int width, int height, double *seconds, double *end_seconds,
    int *backend, int *skipped, char *message, uint32_t capacity, void **texture)
{
    return nv_decode_window_texture_cached(session, target_seconds, seek, epoch, pixels, length, width, height,
        seconds, end_seconds, backend, skipped, message, capacity, texture, nullptr, target_seconds, nullptr);
}

int nv_decode_window_texture_cached(void *session, double target_seconds, int seek, uint64_t epoch,
    uint8_t *pixels, uint32_t length, int width, int height, double *seconds, double *end_seconds,
    int *backend, int *skipped, char *message, uint32_t capacity, void **texture, void *cache,
    double upper_bound, int *hit)
{
    if (texture) { *texture = nullptr; }
    if (hit) { *hit = 0; }
    if (!texture || !end_seconds || !skipped || target_seconds < 0 || (seek != 0 && seek != 1) ||
        (cache && (!hit || !std::isfinite(upper_bound) || upper_bound < 0)))
    {
        report(message, capacity, "Invalid texture window arguments");
        return NV_DECODE_INVALID;
    }
    *skipped = 0;
#ifdef _WIN32
    // Never pin a slice in the decoder's finite D3D11VA texture array.
    cache = nullptr;
#endif
    const auto result = read_frame(session, target_seconds, pixels, length, width, height, seconds, backend,
        seek ? nullptr : skipped, message, capacity, end_seconds, epoch,
        cache ? *static_cast<Neighborhood *>(cache) : Neighborhood{}, upper_bound, hit, texture);
    if (result != NV_DECODE_OK && session)
    {
        // A request can be superseded after GPU completion but before publication.
        static_cast<VideoReader *>(session)->session.TakeTexture();
    }
    return result;
}

void nv_decode_texture_release(void *texture)
{
    nanovideo::media::VideoTexture owned(texture);
}

void *nv_decode_neighbors_create(uint64_t budget)
{
    if (!budget) { return nullptr; }
    try { return new Neighborhood(std::make_shared<FrameNeighborhood>(budget)); }
    catch (...) { return nullptr; }
}

void nv_decode_neighbors_destroy(void *cache)
{
    delete static_cast<Neighborhood *>(cache);
}

void nv_decode_neighbors_usage(void *cache, uint64_t *bytes, uint64_t *stored, uint64_t *hits)
{
    if (cache && bytes && stored && hits)
    {
        (*static_cast<Neighborhood *>(cache))->Usage(*bytes, *stored, *hits);
    }
}

int nv_decode_window_cached(void *session, double target_seconds, int seek, uint64_t epoch,
    uint8_t *pixels, uint32_t length, int width, int height, double *seconds, double *end_seconds,
    int *backend, int *skipped, char *message, uint32_t capacity, void *cache, double upper_bound, int *hit)
{
    if (!end_seconds || !skipped || target_seconds < 0 || (seek != 0 && seek != 1) ||
        (cache && (!hit || !std::isfinite(upper_bound) || upper_bound < 0)))
    {
        report(message, capacity, "Invalid presentation window arguments");
        return NV_DECODE_INVALID;
    }
    *skipped = 0;
    if (hit) { *hit = 0; }
    return read_frame(session, target_seconds, pixels, length, width, height, seconds, backend,
        seek ? nullptr : skipped, message, capacity, end_seconds, epoch,
        cache ? *static_cast<Neighborhood *>(cache) : Neighborhood{}, upper_bound, hit);
}

void nv_decode_set_seek_epoch(void *session, uint64_t epoch)
{
    if (session) { static_cast<VideoReader *>(session)->session.SetSeekEpoch(epoch); }
}

void nv_decode_cancel(void *session)
{
    if (session) { static_cast<VideoReader *>(session)->session.Cancel(); }
}

void nv_decode_destroy(void *session)
{
    delete static_cast<VideoReader *>(session);
}
