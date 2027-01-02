#include "nv_decode.h"
#include <algorithm>
#include <array>
#include <cmath>
#include <cstdint>
#include <filesystem>
#include <fstream>
#include <future>
#include <memory>

namespace
{
int CheckWindows(const std::filesystem::path &path)
{
    constexpr int width = 16, height = 16;
    {
        std::ofstream video(path, std::ios::binary);
        video << "YUV4MPEG2 W16 H16 F2:1 Ip A1:1 C420jpeg\n";
        std::array<char, width * height * 3 / 2> yuv{};
        for (int i = 0; i < 3; ++i)
        {
            yuv.fill(static_cast<char>(128));
            std::fill_n(yuv.begin(), width * height, static_cast<char>(32 + i * 40));
            video << "FRAME\n";
            video.write(yuv.data(), yuv.size());
        }
        if (!video) { return 6; }
    }
    std::array<char, 512> error{};
    std::array<uint8_t, width * height * 4> pixels{};
    void *session = nullptr;
    if (nv_decode_create(&session, 1, error.data(), error.size()) != NV_DECODE_OK) { return 7; }
    std::unique_ptr<void, decltype(&nv_decode_destroy)> owner(session, nv_decode_destroy);
    const auto name = path.u8string();
    if (nv_decode_open(session, reinterpret_cast<const char *>(name.c_str()), 0, 0,
        error.data(), error.size()) != NV_DECODE_OK) { return 8; }
    double start = 0, end = 0;
    int backend = 0, skipped = 0;
    auto read = [&](double target, int seek, uint64_t epoch)
    {
        return nv_decode_window(session, target, seek, epoch, pixels.data(), pixels.size(), width, height,
            &start, &end, &backend, &skipped, error.data(), error.size());
    };
    if (read(0, 0, 0) != NV_DECODE_OK || start != 0 || end != .5 || skipped) { return 9; }
    const auto first = pixels;
    if (read(.5, 0, 0) != NV_DECODE_OK || start != .5 || end != 1 || skipped || pixels == first) { return 10; }
    if (read(1, 0, 0) != NV_DECODE_OK || start != 1 || !std::isinf(end) || end < 0) { return 11; }
    nv_decode_set_seek_epoch(session, 1);
    if (read(0, 1, 0) != NV_DECODE_SUPERSEDED) { return 12; }
    if (read(0, 1, 1) != NV_DECODE_OK || start != 0 || end != .5 || pixels != first) { return 13; }
    uint64_t seekNs = 0, codecNs = 0, conversionNs = 0;
    double keyframe = 0;
    if (!nv_decode_last_timing(session, 0, &seekNs, &codecNs, &conversionNs, &keyframe) ||
        (!seekNs && !codecNs && !conversionNs) || keyframe > 0) { return 27; }
    nv_decode_set_seek_epoch(session, 2);
    if (read(1, 0, 1) != NV_DECODE_SUPERSEDED) { return 14; }
    if (read(0, 1, 2) != NV_DECODE_OK || read(1, 0, 2) != NV_DECODE_OK || !skipped) { return 15; }
    constexpr uint64_t budget = 65536;
    std::unique_ptr<void, decltype(&nv_decode_neighbors_destroy)> cache(
        nv_decode_neighbors_create(budget), nv_decode_neighbors_destroy);
    if (!cache) { return 16; }
    int hit = 0;
    auto cached = [&](double target, int seek, uint64_t epoch)
    {
        return nv_decode_window_cached(session, target, seek, epoch, pixels.data(), pixels.size(), width, height,
            &start, &end, &backend, &skipped, error.data(), error.size(), cache.get(), target, &hit);
    };
    if (cached(0, 1, 2) != NV_DECODE_OK) { return 17; }
    uint64_t retained = 0, selected = 0, hits = 0;
    nv_decode_neighbors_usage(cache.get(), &retained, &selected, &hits);
    if (selected != 1 || !retained || hits) { return 22; }
    if (cached(1, 0, 2) != NV_DECODE_OK || !skipped) { return 23; }
    uint64_t bytes = 0, stored = 0;
    nv_decode_neighbors_usage(cache.get(), &bytes, &stored, &hits);
    if (bytes <= retained || bytes > budget || stored != selected + 1 || hits) { return 18; }
    nv_decode_set_seek_epoch(session, 3);
    if (cached(.5, 1, 2) != NV_DECODE_SUPERSEDED) { return 19; }
    if (cached(.5, 1, 3) != NV_DECODE_OK || start != .5 || end != 1 || !hit) { return 20; }
    nv_decode_neighbors_usage(cache.get(), &bytes, &stored, &hits);
    if (bytes <= retained || bytes > budget || stored != selected + 2 || hits != 1) { return 21; }
    if (cached(0, 1, 3) != NV_DECODE_OK || !hit || start != 0 || end != .5 || pixels != first) { return 24; }
    if (cached(0, 0, 3) != NV_DECODE_OK || !hit || start != 0 || end != .5 || pixels != first) { return 25; }
    return 0;
}
}

int main()
{
    // A worker may begin loading the first video before its transfer warmup finishes.
    auto warmup = std::async(std::launch::async, nv_decode_prepare_transfer);
    if (nv_decode_prepare_transfer() != NV_DECODE_OK || warmup.get() != NV_DECODE_OK)
    {
        return 26;
    }
    std::array<char, 512> error{};
    void *session = nullptr;
    if (nv_decode_create(&session, 42, error.data(), error.size()) != NV_DECODE_INVALID || session || !*error.data())
    {
        return 1;
    }
    if (nv_decode_create(&session, 1, error.data(), error.size()) != NV_DECODE_OK || !session)
    {
        return 2;
    }
    const auto invalid = nv_decode_open(session, "relative.mp4", 0, 0, error.data(), error.size());
    nv_decode_destroy(session);
    if (invalid != NV_DECODE_INVALID || !*error.data())
    {
        return 3;
    }
    if (nv_decode_create(&session, 0, error.data(), error.size()) != NV_DECODE_OK)
    {
        return 4;
    }
    nv_decode_cancel(session);
    const auto cancelled = nv_decode_open(session, "cancelled.mp4", 0, 0, error.data(), error.size());
    nv_decode_destroy(session);
    nv_decode_destroy(nullptr);
    if (cancelled != NV_DECODE_CANCELLED) { return 5; }
    const auto path = std::filesystem::absolute("presentation-window.y4m");
    if (std::filesystem::exists(path)) { return 22; }
    const auto result = CheckWindows(path);
    std::filesystem::remove(path);
    return result;
}
