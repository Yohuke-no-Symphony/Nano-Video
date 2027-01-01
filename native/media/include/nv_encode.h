#pragma once
#include "nv_media.h"

#ifdef __cplusplus
extern "C" {
#endif

typedef struct nv_encoder nv_encoder;

enum nv_encode_codec
{
    NV_ENCODE_H264 = 0,
    NV_ENCODE_HEVC = 1,
    NV_ENCODE_VP8 = 2,
    NV_ENCODE_VP9 = 3,
    NV_ENCODE_AV1 = 4,
    NV_ENCODE_PRORES_4444 = 5,
    NV_ENCODE_PRORES_4444_XQ = 6
};
enum nv_encode_mode { NV_ENCODE_AUTO = 0, NV_ENCODE_CPU = 1, NV_ENCODE_GPU = 2 };
enum nv_encode_container { NV_ENCODE_MP4 = 0, NV_ENCODE_MKV = 1, NV_ENCODE_WEBM = 2, NV_ENCODE_MOV = 3 };
enum nv_encode_rate { NV_RATE_AUTO = 0, NV_RATE_QUALITY = 1, NV_RATE_VBR = 2, NV_RATE_CBR = 3 };
enum nv_encode_result
{
    NV_ENCODE_OK = 0,
    NV_ENCODE_INVALID = 1,
    NV_ENCODE_UNAVAILABLE = 2,
    NV_ENCODE_FAILED = 3,
    NV_ENCODE_CANCELLED = 4
};

typedef struct nv_encode_config
{
    uint32_t size;
    int32_t codec;
    int32_t mode;
    int32_t width;
    int32_t height;
    int32_t fps_num;
    int32_t fps_den;
    int32_t container;
    int32_t rate_control;
    int32_t quality;
    int32_t video_bitrate;
    int32_t speed;
    int32_t alpha;
} nv_encode_config;

/* Paths and titles are UTF-8. The caller owns both output paths, including cleanup on failure. */
NV_API int32_t nv_encoder_create(const nv_encode_config *config, const char *video_path, nv_encoder **encoder,
    char *error, int32_t capacity);
/* Same-device hardware frames only. The session retains the MTLDevice or ID3D11Device. */
NV_API int32_t nv_encoder_create_gpu(const nv_encode_config *config, const char *video_path, void *device,
    nv_encoder **encoder, char *error, int32_t capacity);
NV_API const char *nv_encoder_name(const nv_encoder *encoder);
NV_API const char *nv_encoder_fallback(const nv_encoder *encoder);
NV_API const char *nv_encoder_error(const nv_encoder *encoder);
NV_API int32_t nv_encoder_chapter(nv_encoder *encoder, int64_t start_ms, int64_t end_ms, const char *title);
/* BGRA is borrowed for this call only. Alpha, when enabled, requires straight BGRA.
   Frame indices start at zero and increase by one. */
NV_API int32_t nv_encoder_push(nv_encoder *encoder, const uint8_t *bgra, uint64_t bytes, int32_t stride, int64_t index);
/* Borrow a completed single-sample BGRA8Unorm MTLTexture or ID3D11Texture2D for this call only. */
NV_API int32_t nv_encoder_push_gpu(nv_encoder *encoder, void *texture, int64_t index);
/* Borrow a completed texture through the next GPU write, mux or destroy call.
   At most one conversion remains outstanding. A failed write also releases the prior input. */
NV_API int32_t nv_encoder_queue_gpu(nv_encoder *encoder, void *texture, int64_t index);
/* Microseconds since the first encoded packet was received, or -1 until then. */
NV_API int64_t nv_encoder_first_packet_age_us(const nv_encoder *encoder);
/* Flushes and closes the video, then muxes the optional first audio stream into the chosen container. */
NV_API int32_t nv_encoder_mux(nv_encoder *encoder, const char *output_path, const char *audio_path);
/* Only cancellation can run concurrently. Destroy after all calls have returned. */
NV_API void nv_encoder_cancel(nv_encoder *encoder);
NV_API void nv_encoder_destroy(nv_encoder *encoder);

#ifdef __cplusplus
}
#endif
