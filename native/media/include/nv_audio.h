// SPDX-License-Identifier: GPL-3.0-only
// Adapted for NanoVideo from AegiNext audio/include/aeginext_audio.h at dc09609d4965.
#pragma once
#include "nv_media.h"

#ifdef __cplusplus
extern "C" {
#endif

enum { NV_AUDIO_OK = 0, NV_AUDIO_EOF = 1, NV_AUDIO_ERROR = 2, NV_AUDIO_CANCELLED = 6 };
NV_API int nv_audio_decoder_create(void **decoder, char *error, uint32_t capacity);
NV_API int nv_audio_decoder_set_timestamp_policy(void *decoder, int policy, char *error, uint32_t capacity);
NV_API int nv_audio_decoder_open(void *decoder, const char *path, int stream, int rate, int channels, char *error, uint32_t capacity);
NV_API int nv_audio_decoder_read(void *decoder, float *samples, int frame_capacity, int *frames, int64_t *start_sample, char *error, uint32_t capacity);
NV_API int nv_audio_decoder_seek(void *decoder, int64_t sample, char *error, uint32_t capacity);
NV_API void nv_audio_decoder_cancel(void *decoder);
NV_API void nv_audio_decoder_destroy(void *decoder);
NV_API int nv_audio_output_create(void **output, int rate, int channels, char *error, uint32_t capacity);
NV_API int nv_audio_output_write(void *output, const float *samples, int frames, char *error, uint32_t capacity);
NV_API int nv_audio_output_pause(void *output, int pause, char *error, uint32_t capacity);
NV_API int nv_audio_output_set_gain(void *output, float gain, char *error, uint32_t capacity);
NV_API int nv_audio_output_get_gain(void *output, float *gain, char *error, uint32_t capacity);
NV_API void nv_audio_output_destroy(void *output);
NV_API int nv_audio_output_clock(void *output, int64_t *played, int32_t *queued, char *error, uint32_t capacity);

#ifdef __cplusplus
}
#endif
