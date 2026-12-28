#include "nv_decode.h"
#include <array>
#include <cstdint>

int main()
{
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
    return cancelled == NV_DECODE_CANCELLED ? 0 : 5;
}
