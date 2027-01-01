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
    return nv_audio_output_clock(nullptr, &played, &queued, error.data(), error.size()) && *error.data() ? 0 : 3;
}
