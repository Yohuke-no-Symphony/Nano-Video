#include "frame_neighborhood.h"
#include <algorithm>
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
    if (frame.nb_side_data || frame.metadata || frame.nb_extended_buf || frame.opaque_ref ||
        frame.decode_error_flags || (frame.flags & (AV_FRAME_FLAG_CORRUPT | AV_FRAME_FLAG_INTERLACED)))
    {
        return 0;
    }
    uint64_t bytes = sizeof(AVFrame);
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
    double target, double reverseStep)
{
    // Choose which already-decoded intervals to retain. Actual lookups always check both original PTS bounds.
    const auto duration = end - start;
    if (duration <= 0 || target - end > MAX_FRAMES * std::max(reverseStep, duration)) { return; }
    if (reverseStep > duration && target - end >= duration)
    {
        const auto predicted = target - std::floor((target - start) / reverseStep) * reverseStep;
        if (predicted >= end) { return; }
    }
    const auto size = Footprint(*frame, owner->Info().activeBackend, budget_);
    if (!size || sizeof(Entry) > budget_ - size) { return; }
    const auto bytes = size + sizeof(Entry);
    std::lock_guard lock(gate_);
    if (HasOutput(owner, start)) { return; }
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

void FrameNeighborhood::RememberOutput(const DecoderSession *owner, const AVFrame &frame, double start, double end)
{
    // The selected frame was already downloaded for presentation. Retain its smaller
    // native planes, never another GPU surface or a second BGRA copy.
    const auto size = Footprint(frame, DecoderBackend::Software, budget_);
    if (!size || size >= static_cast<uint64_t>(frame.width) * frame.height * 4 ||
        size + sizeof(Entry) > budget_ / (MAX_FRAMES * 2) || !(start < end))
    {
        return;
    }
    const auto bytes = size + sizeof(Entry);
    std::lock_guard lock(gate_);
    if (HasOutput(owner, start)) { return; }
    FramePointer copy(av_frame_clone(&frame));
    if (!copy) { return; }
    TrimOutputs(bytes);
    if (bytes_ > budget_ - bytes) { return; }
    if (outputs_.size() == MAX_OUTPUTS)
    {
        bytes_ -= outputs_.front().bytes;
        outputs_.erase(outputs_.begin());
    }
    outputs_.push_back({owner, std::move(copy), start, end, bytes});
    bytes_ += bytes;
    ++stored_;
}

FramePointer FrameNeighborhood::Take(const DecoderSession *owner, double target, double &start, double &end)
{
    std::lock_guard lock(gate_);
    for (auto it = outputs_.begin(); it != outputs_.end(); ++it)
    {
        if (it->owner != owner || it->start > target || it->end <= target) { continue; }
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
