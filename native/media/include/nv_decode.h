#pragma once
#include "nv_media.h"

#ifdef __cplusplus
extern "C" {
#endif

enum { NV_DECODE_OK = 0, NV_DECODE_EOF = 1, NV_DECODE_INVALID = 2, NV_DECODE_CANCELLED = 6, NV_DECODE_SUPERSEDED = 10 };
NV_API int nv_decode_create(void **session, int mode, char *error, uint32_t capacity);
NV_API int nv_decode_open(void *session, const char *path, int stream, int rotation, char *error, uint32_t capacity);
NV_API int nv_decode_read(void *session, double seek_seconds, uint8_t *pixels, uint32_t length,
    int width, int height, double *seconds, int *backend, char *message, uint32_t capacity);
// Advance from the current decoder cursor, without seeking. If the very next
// frame is later than the target, return that adjacent frame with skipped = 0.
// Equal timestamps share one display interval. The last image owns it.
NV_API int nv_decode_forward(void *session, double target_seconds, uint8_t *pixels, uint32_t length,
    int width, int height, double *seconds, int *backend, int *skipped, char *message, uint32_t capacity);
// Return the next distinct presentation time without converting the adjacent image.
// A positive infinite end denotes the final interval. seek = 0 advances like nv_decode_forward.
NV_API int nv_decode_window(void *session, double target_seconds, int seek, uint64_t epoch,
    uint8_t *pixels, uint32_t length, int width, int height, double *seconds, double *end_seconds,
    int *backend, int *skipped, char *message, uint32_t capacity);
// May overlap a window read. Start at epoch zero and increase to supersede an obsolete
// selection. After NV_DECODE_SUPERSEDED, the next read must seek using the new epoch.
NV_API void nv_decode_set_seek_epoch(void *session, uint64_t epoch);
NV_API void *nv_decode_neighbors_create(uint64_t budget);
NV_API void nv_decode_neighbors_destroy(void *cache);
NV_API void nv_decode_neighbors_usage(void *cache, uint64_t *bytes, uint64_t *stored, uint64_t *hits);
// An exact neighbor hit leaves the decoder cursor untouched. The caller must not append that
// result to the contiguous forward window or drop the frames around its current position.
NV_API int nv_decode_window_cached(void *session, double target_seconds, int seek, uint64_t epoch,
    uint8_t *pixels, uint32_t length, int width, int height, double *seconds, double *end_seconds,
    int *backend, int *skipped, char *message, uint32_t capacity, void *cache, double upper_bound, int *hit);
NV_API void nv_decode_cancel(void *session);
NV_API void nv_decode_destroy(void *session);

#ifdef __cplusplus
}
#endif
