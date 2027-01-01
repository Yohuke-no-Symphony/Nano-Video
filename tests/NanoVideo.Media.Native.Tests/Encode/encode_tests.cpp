#include "nv_encode.h"
#include <array>
#include <cstdio>
#include <filesystem>
#include <fstream>
#include <memory>
#include <stdexcept>
#include <string>

namespace
{
void Check(bool condition, const char *message)
{
    if (!condition)
    {
        throw std::runtime_error(message);
    }
}

void Encode(int codec, int container, const char *backend, const char *path, int rate = NV_RATE_AUTO, bool alpha = false)
{
    constexpr int pitch = 128 * 4 + 16;
    std::array<uint8_t, pitch * 72> pixels{};
    char error[1024]{};
    nv_encode_config config{sizeof(config), codec, NV_ENCODE_CPU, 128, 72, 30000, 1001,
        container, rate, 24, 1000000, 2, alpha};
    nv_encoder *raw = nullptr;
    auto create = [&]()
    {
        return nv_encoder_create(&config, "intermediate.nut", &raw, error, sizeof(error));
    };
    config.width = 127;
    Check(create() != 0 && !raw, "Odd canvas width was accepted");
    config.width = 128;
    Check(create() == 0, error);
    std::unique_ptr<nv_encoder, decltype(&nv_encoder_destroy)> session(raw, nv_encoder_destroy);
    Check(std::string(nv_encoder_name(raw)) == backend,
        "Software request used a different backend");
    Check(!*nv_encoder_fallback(raw), "CPU selection cannot be a fallback");
    Check(nv_encoder_first_packet_age_us(raw) == -1, "Unexpected packet before the first frame");
    Check(nv_encoder_chapter(raw, 0, 100, "Intro") == 0, nv_encoder_error(raw));
    for (int i = 0; i < 3; ++i)
    {
        pixels[2] = static_cast<uint8_t>(i * 60);
        if (nv_encoder_push(raw, pixels.data(), pixels.size(), pitch, i) != 0)
        {
            throw std::runtime_error(nv_encoder_error(raw));
        }
    }
    if (nv_encoder_mux(raw, path, nullptr) != 0)
    {
        throw std::runtime_error(nv_encoder_error(raw));
    }
    Check(std::filesystem::file_size(path) > 0, "Empty video");
    Check(nv_encoder_first_packet_age_us(raw) >= 0, "Missing first packet timestamp after finalization");
    Check(nv_encoder_push(raw, pixels.data(), pixels.size(), pitch, 3) != 0, "Write after drain succeeded");
    session.reset();
    std::filesystem::remove("intermediate.nut");
    std::filesystem::remove(path);
    if (codec != NV_ENCODE_H264 && codec != NV_ENCODE_HEVC)
    {
        return;
    }

    Check(create() == 0, error);
    session.reset(raw);
    Check(nv_encoder_push(raw, pixels.data(), 128 * 72 * 4, 128 * 4, 0) == 0,
        "Tightly packed input rejected");
    std::ofstream("protected.mp4") << "previous";
    Check(nv_encoder_mux(raw, "protected.mp4", nullptr) != 0, "Overwrote a preexisting MP4");
    Check(std::filesystem::file_size("protected.mp4") == 8, "Modified a preexisting MP4");
    session.reset();
    std::filesystem::remove("protected.mp4");
    std::filesystem::remove("intermediate.nut");

    Check(create() == 0, error);
    session.reset(raw);
    Check(nv_encoder_push(raw, pixels.data(), 32, pitch, 0) != 0, "Short frame was read");
    nv_encoder_cancel(raw);
    Check(nv_encoder_push(raw, pixels.data(), pixels.size(), pitch, 0) == NV_ENCODE_CANCELLED,
        "Cancellation was ignored");
    session.reset();
    std::filesystem::remove("intermediate.nut");
}

void RejectInvalidConfigurations()
{
    nv_encode_config config{sizeof(config), NV_ENCODE_H264, NV_ENCODE_CPU, 128, 72, 24, 1,
        NV_ENCODE_WEBM, NV_RATE_AUTO, 24, 1000000, 2, 0};
    auto reject = [&]()
    {
        char error[1024]{};
        nv_encoder *handle = nullptr;
        Check(nv_encoder_create(&config, "invalid.nut", &handle, error, sizeof(error)) != NV_ENCODE_OK &&
            !handle && *error && !std::filesystem::exists("invalid.nut"), "Invalid encoder configuration was accepted");
    };
    reject();
    config.codec = NV_ENCODE_VP8;
    config.container = NV_ENCODE_MP4;
    reject();
    config.codec = NV_ENCODE_AV1;
    config.rate_control = NV_RATE_QUALITY;
    config.quality = 0;
    reject();
    config.rate_control = NV_RATE_VBR;
    config.video_bitrate = -1;
    reject();
    config.rate_control = NV_RATE_AUTO;
    config.alpha = 1;
    reject();
    config.codec = NV_ENCODE_PRORES_4444;
    reject();
    config.container = NV_ENCODE_MOV;
    config.mode = NV_ENCODE_GPU;
    reject();
    config.size = 28;
    reject();
}
}

int main()
{
    const auto original = std::filesystem::current_path();
    const auto scratch = original / "encode-test-work";
    if (!std::filesystem::create_directory(scratch))
    {
        return 2;
    }
    int result = 0;
    try
    {
        std::filesystem::current_path(scratch);
        RejectInvalidConfigurations();
        Encode(NV_ENCODE_H264, NV_ENCODE_MP4, "libx264", "result.mp4");
        Encode(NV_ENCODE_HEVC, NV_ENCODE_MP4, "libx265", "result.mp4");
        Encode(NV_ENCODE_PRORES_4444, NV_ENCODE_MOV, "prores_ks", "result.mov", NV_RATE_AUTO, true);
        Encode(NV_ENCODE_PRORES_4444_XQ, NV_ENCODE_MOV, "prores_ks", "result.mov", NV_RATE_AUTO, true);
        for (int rate : {NV_RATE_QUALITY, NV_RATE_VBR, NV_RATE_CBR})
        {
            Encode(NV_ENCODE_H264, NV_ENCODE_MKV, "libx264", "result.mkv", rate);
            Encode(NV_ENCODE_HEVC, NV_ENCODE_MKV, "libx265", "result.mkv", rate);
            Encode(NV_ENCODE_VP8, NV_ENCODE_WEBM, "libvpx", "result.webm", rate);
            Encode(NV_ENCODE_VP9, NV_ENCODE_WEBM, "libvpx-vp9", "result.webm", rate);
            Encode(NV_ENCODE_AV1, NV_ENCODE_WEBM, "libsvtav1", "result.webm", rate);
        }
    }
    catch (const std::exception &error)
    {
        std::fprintf(stderr, "%s\n", error.what());
        result = 1;
    }
    std::filesystem::current_path(original);
    std::filesystem::remove_all(scratch);
    return result;
}
