#include "frame_neighborhood.h"
#include <algorithm>
#include <chrono>
#include <cmath>
#ifdef __APPLE__
#include <CoreVideo/CoreVideo.h>
#endif

namespace nanovideo::media
{
namespace
{
// Reject buffers whose retained size or surface pool capacity cannot be established.
uint64_t Footprint(const AVFrame &frame, DecoderBackend backend, uint64_t budget)
{
    if (frame.metadata || frame.nb_extended_buf || frame.opaque_ref ||
        frame.decode_error_flags || (frame.flags & (AV_FRAME_FLAG_CORRUPT | AV_FRAME_FLAG_INTERLACED)))
    {
        return 0;
    }
    uint64_t bytes = sizeof(AVFrame);
    // HEVC can repeat the encoder's unregistered SEI on every frame. Count the
    // complete backing buffer and keep rejecting unaccounted or display metadata.
    for (int i = 0; i < frame.nb_side_data; ++i)
    {
        const auto *side = frame.side_data[i];
        constexpr uint64_t OVERHEAD = sizeof(AVFrameSideData *) + sizeof(AVFrameSideData) + sizeof(AVBufferRef);
        if (side->type != AV_FRAME_DATA_SEI_UNREGISTERED || side->metadata || !side->buf ||
            bytes >= budget || OVERHEAD > budget - bytes || side->buf->size > budget - bytes - OVERHEAD)
        {
            return 0;
        }
        bytes += OVERHEAD + side->buf->size;
    }
    if (backend != DecoderBackend::Software)
    {
#ifdef __APPLE__
        if (backend != DecoderBackend::VideoToolbox || frame.format != AV_PIX_FMT_VIDEOTOOLBOX || !frame.data[3] ||
            (frame.hw_frames_ctx && reinterpret_cast<const AVHWFramesContext *>(frame.hw_frames_ctx->data)->initial_pool_size))
        {
            return 0;
        }
        const auto size = CVPixelBufferGetDataSize(reinterpret_cast<CVPixelBufferRef>(frame.data[3]));
        if (!size || bytes >= budget || size > budget - bytes) { return 0; }
        bytes += size;
#else
        return 0;
#endif
    }
    else if (frame.hw_frames_ctx || !frame.buf[0])
    {
        return 0;
    }
    // AVFrame planes can share one allocation. Count the backing buffer references, not plane strides.
    for (const auto *buffer : frame.buf)
    {
        if (!buffer) { continue; }
        if (bytes >= budget || buffer->size > budget - bytes) { return 0; }
        bytes += buffer->size;
    }
    return bytes;
}
}

void FrameNeighborhood::Remember(const DecoderSession *owner, FramePointer frame, double start, double end,
    double target, double reverseStep, GpuConverter *converter)
{
    // Choose which already-decoded intervals to retain. Actual lookups always check both original PTS bounds.
    const auto duration = end - start;
    if (duration <= 0 || target - end > MAX_FRAMES * std::max(reverseStep, duration)) { return; }
    if (converter && frame->format == AV_PIX_FMT_VIDEOTOOLBOX && target - end < MAX_FRAMES * duration)
    {
        // Reversing a fast drag often lands between previously requested frames. While the
        // cache is cold, detach nearby planes already decoded on the way to the target.
        // Leave space for actual requests and stop copying once the working set fills.
        bool warming;
        {
            std::lock_guard lock(gate_);
            warming = outputs_.size() < MAX_OUTPUTS * 3 / 4 && bytes_ < budget_ / 4 * 3;
        }
        if (warming)
        {
            RememberOutput(owner, *frame, start, end, converter);
            return;
        }
#ifdef __APPLE__
        // After warmup, only detach expensive intervals already decoded near the
        // request. Index distance estimates work, never the PTS used for lookup.
        if (frame->pts != AV_NOPTS_VALUE)
        {
            auto *stream = owner->SourceStream();
            const auto pts = frame->time_base.num > 0 && frame->time_base.den > 0
                ? av_rescale_q(frame->pts, frame->time_base, stream->time_base) : frame->pts;
            const auto key = av_index_search_timestamp(stream, pts, AVSEEK_FLAG_BACKWARD);
            const auto index = av_index_search_timestamp(stream, pts, AVSEEK_FLAG_BACKWARD | AVSEEK_FLAG_ANY);
            if (key >= 0 && index >= key && static_cast<size_t>(index - key) >= MAX_FRAMES * 2)
            {
                RememberOutput(owner, *frame, start, end, converter, true);
            }
        }
#endif
    }
    if (reverseStep > duration && target - end >= duration)
    {
        const auto predicted = target - std::floor((target - start) / reverseStep) * reverseStep;
        if (predicted >= end) { return; }
    }
    const auto size = Footprint(*frame, owner->Info().activeBackend, budget_);
    if (!size || sizeof(Entry) > budget_ - size) { return; }
    StoreNeighbor(owner, std::move(frame), start, end, size + sizeof(Entry));
}

void FrameNeighborhood::StoreNeighbor(const DecoderSession *owner, FramePointer frame,
    double start, double end, uint64_t bytes)
{
    std::lock_guard lock(gate_);
    if (HasOutput(owner, start)) { return; }
    for (auto it = entries_.begin(); it != entries_.end(); ++it)
    {
        if (it->owner == owner && it->start == start)
        {
            std::rotate(it, it + 1, entries_.end());
            return;
        }
    }
    TrimOutputs(bytes);
    // Even a large budget must leave the decoder room to make forward progress.
    while (entries_.size() >= MAX_FRAMES || bytes_ > budget_ - bytes)
    {
        bytes_ -= entries_.front().bytes;
        entries_.erase(entries_.begin());
    }
    entries_.push_back({owner, std::move(frame), start, end, bytes});
    bytes_ += bytes;
    ++stored_;
}

bool FrameNeighborhood::HasOutput(const DecoderSession *owner, double start) const
{
    return std::any_of(outputs_.begin(), outputs_.end(), [&](const Entry &entry)
    {
        return entry.owner == owner && entry.start == start;
    });
}

void FrameNeighborhood::TrimOutputs(uint64_t incoming)
{
    while (!outputs_.empty() && bytes_ > budget_ - incoming)
    {
        bytes_ -= outputs_.front().bytes;
        outputs_.erase(outputs_.begin());
    }
}

bool FrameNeighborhood::HasSpareSpace(uint64_t bytes) const
{
    return outputs_.size() < MAX_OUTPUTS - MAX_FRAMES && bytes <= (budget_ - bytes_) / (MAX_FRAMES + 1);
}

void FrameNeighborhood::RememberOutput(const DecoderSession *owner, const AVFrame &frame, double start, double end,
    [[maybe_unused]] GpuConverter *converter, bool spareOnly)
{
    if (!(start < end)) { return; }
    FramePointer copy;
    std::shared_future<bool> ready;
    auto size = Footprint(frame, DecoderBackend::Software, budget_);
    if (frame.format == AV_PIX_FMT_VIDEOTOOLBOX)
    {
#ifdef __APPLE__
        size = Footprint(frame, owner->Info().activeBackend, budget_);
        if (!size || sizeof(Entry) > budget_ - size) { return; }
        {
            std::lock_guard lock(gate_);
            if (HasOutput(owner, start) || (spareOnly && !HasSpareSpace(size + sizeof(Entry)))) { return; }
        }
        if (converter && size + sizeof(Entry) <= budget_ / (MAX_FRAMES * 2))
        {
            copy.reset(converter->CopyPlanes(frame, ready));
        }
        if (!copy)
        {
            if (spareOnly) { return; }
            copy.reset(av_frame_clone(&frame));
            if (copy) { StoreNeighbor(owner, std::move(copy), start, end, size + sizeof(Entry)); }
            return;
        }
        size = Footprint(*copy, owner->Info().activeBackend, budget_);
#else
        return;
#endif
    }
    // Reserve long-lived slots for smaller independent planes, never a decoder surface.
    if (!size || size >= static_cast<uint64_t>(frame.width) * frame.height * 4 ||
        size + sizeof(Entry) > budget_ / (MAX_FRAMES * 2))
    {
        return;
    }
    const auto bytes = size + sizeof(Entry);
    std::lock_guard lock(gate_);
    // Recheck after the GPU copy. Another decoder can fill this shared cache meanwhile.
    if (HasOutput(owner, start) || (spareOnly && !HasSpareSpace(bytes))) { return; }
    if (!copy) { copy.reset(av_frame_clone(&frame)); }
    if (!copy) { return; }
    TrimOutputs(bytes);
    if (bytes_ > budget_ - bytes) { return; }
    if (outputs_.size() == MAX_OUTPUTS)
    {
        bytes_ -= outputs_.front().bytes;
        outputs_.erase(outputs_.begin());
    }
    outputs_.push_back({owner, std::move(copy), start, end, bytes, std::move(ready)});
    bytes_ += bytes;
    ++stored_;
}

FramePointer FrameNeighborhood::Take(const DecoderSession *owner, double target, double &start, double &end)
{
    std::unique_lock lock(gate_);
    for (auto it = outputs_.begin(); it != outputs_.end();)
    {
        if (it->owner != owner || it->start > target || it->end <= target)
        {
            ++it;
            continue;
        }
        if (it->ready.valid())
        {
            // A different decoder can evict this entry while the GPU is copying its planes.
            if (it->ready.wait_for(std::chrono::seconds::zero()) != std::future_status::ready)
            {
                auto ready = it->ready;
                lock.unlock();
                ready.wait();
                lock.lock();
                it = outputs_.begin();
                continue;
            }
            if (!it->ready.get())
            {
                bytes_ -= it->bytes;
                outputs_.erase(it);
                return {};
            }
            it->ready = {};
        }
        FramePointer copy(av_frame_clone(it->frame.get()));
        if (!copy) { return {}; }
        start = it->start;
        end = it->end;
        std::rotate(it, it + 1, outputs_.end());
        ++hits_;
        return copy;
    }
    for (auto it = entries_.begin(); it != entries_.end(); ++it)
    {
        if (it->owner != owner || it->start > target || it->end <= target) { continue; }
        start = it->start;
        end = it->end;
        auto frame = std::move(it->frame);
        bytes_ -= it->bytes;
        entries_.erase(it);
        ++hits_;
        return frame;
    }
    return {};
}

void FrameNeighborhood::Forget(const DecoderSession *owner)
{
    std::lock_guard lock(gate_);
    auto owned = [&](const Entry &entry)
    {
        if (entry.owner != owner) { return false; }
        bytes_ -= entry.bytes;
        return true;
    };
    std::erase_if(entries_, owned);
    std::erase_if(outputs_, owned);
}

void FrameNeighborhood::Usage(uint64_t &bytes, uint64_t &stored, uint64_t &hits)
{
    std::lock_guard lock(gate_);
    bytes = bytes_;
    stored = stored_;
    hits = hits_;
}
}
