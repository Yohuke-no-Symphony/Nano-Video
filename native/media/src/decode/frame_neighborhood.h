#pragma once
#include "media_core.h"
#include <mutex>
#include <vector>

namespace nanovideo::media
{
// A scrub tree shares one budget. Only a few neighboring frames may hold decoder surfaces.
class FrameNeighborhood final
{
public:
    explicit FrameNeighborhood(uint64_t budget) : budget_(budget)
    {
        entries_.reserve(MAX_FRAMES);
        outputs_.reserve(MAX_OUTPUTS);
    }
    void Remember(const DecoderSession *owner, FramePointer frame, double start, double end, double target,
        double reverseStep, GpuConverter *converter);
    void RememberOutput(const DecoderSession *owner, const AVFrame &frame, double start, double end,
        GpuConverter *converter = nullptr, bool spareOnly = false);
    FramePointer Take(const DecoderSession *owner, double target, double &start, double &end);
    void Forget(const DecoderSession *owner);
    void Usage(uint64_t &bytes, uint64_t &stored, uint64_t &hits);
private:
    static constexpr size_t MAX_FRAMES = 8;
    static constexpr size_t MAX_OUTPUTS = 256;
    struct Entry
    {
        const DecoderSession *owner;
        FramePointer frame;
        double start, end;
        uint64_t bytes;
        std::shared_future<bool> ready{};
    };
    std::mutex gate_;
    std::vector<Entry> entries_;
    std::vector<Entry> outputs_;
    void StoreNeighbor(const DecoderSession *owner, FramePointer frame, double start, double end, uint64_t bytes);
    bool HasOutput(const DecoderSession *owner, double start) const;
    bool HasSpareSpace(uint64_t bytes) const;
    void TrimOutputs(uint64_t incoming);
    uint64_t budget_, bytes_ = 0, stored_ = 0, hits_ = 0;
};
}
