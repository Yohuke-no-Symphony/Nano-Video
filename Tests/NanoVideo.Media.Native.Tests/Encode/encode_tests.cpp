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

void Encode(int codec)
{
    constexpr int pitch = 128 * 4 + 16;
    std::array<uint8_t, pitch * 72> pixels{};
    char error[1024]{};
    nv_encode_config config{sizeof(config), codec, NV_ENCODE_CPU, 128, 72, 30000, 1001};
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
    Check(std::string(nv_encoder_name(raw)) == (codec == NV_ENCODE_H264 ? "libx264" : "libx265"),
        "Software request used a different backend");
    Check(!*nv_encoder_fallback(raw), "CPU selection cannot be a fallback");
    Check(nv_encoder_chapter(raw, 0, 100, "Intro") == 0, nv_encoder_error(raw));
    for (int i = 0; i < 3; ++i)
    {
        pixels[2] = static_cast<uint8_t>(i * 60);
        if (nv_encoder_push(raw, pixels.data(), pixels.size(), pitch, i) != 0)
        {
            throw std::runtime_error(nv_encoder_error(raw));
        }
    }
    if (nv_encoder_mux(raw, "result.mp4", nullptr) != 0)
    {
        throw std::runtime_error(nv_encoder_error(raw));
    }
    Check(std::filesystem::file_size("result.mp4") > 0, "Empty MP4");
    Check(nv_encoder_push(raw, pixels.data(), pixels.size(), pitch, 3) != 0, "Write after drain succeeded");
    session.reset();
    std::filesystem::remove("intermediate.nut");
    std::filesystem::remove("result.mp4");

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
        for (int codec : {NV_ENCODE_H264, NV_ENCODE_HEVC})
        {
            Encode(codec);
            std::filesystem::remove("intermediate.nut");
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
