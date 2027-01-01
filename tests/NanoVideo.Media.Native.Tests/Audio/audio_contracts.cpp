#include "nv_audio.h"
#include <array>

int main()
{
    std::array<char, 512> error{};
    void *session = nullptr;
    if (nv_audio_decoder_create(&session, error.data(), error.size()) || !session)
    {
        return 1;
    }
    const auto invalid = nv_audio_decoder_open(session, "invalid", 0, 48000, 3, error.data(), error.size());
    nv_audio_decoder_cancel(session);
    const auto cancelled = nv_audio_decoder_open(session, "invalid", 0, 48000, 2, error.data(), error.size());
    nv_audio_decoder_destroy(session);
    nv_audio_decoder_destroy(nullptr);
    if (!invalid || cancelled != NV_AUDIO_CANCELLED)
    {
        return 2;
    }
    int64_t played = 0;
    int32_t queued = 0;
    if (!nv_audio_output_clock(nullptr, &played, &queued, error.data(), error.size()) || !*error.data())
    {
        return 3;
    }
    float gain = 1;
    if (nv_audio_output_set_gain(nullptr, gain, error.data(), error.size()) != NV_AUDIO_ERROR || !*error.data())
    {
        return 4;
    }
    if (nv_audio_output_get_gain(nullptr, &gain, error.data(), error.size()) != NV_AUDIO_ERROR || !*error.data())
    {
        return 5;
    }
    return 0;
}
