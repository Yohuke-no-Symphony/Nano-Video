#pragma once
#include "nv_media.h"

#ifdef __cplusplus
extern "C" {
#endif

enum { NV_DECODE_OK = 0, NV_DECODE_EOF = 1, NV_DECODE_INVALID = 2, NV_DECODE_CANCELLED = 6 };
NV_API int nv_decode_create(void **session, int mode, char *error, uint32_t capacity);
NV_API int nv_decode_open(void *session, const char *path, int stream, int rotation, char *error, uint32_t capacity);
NV_API int nv_decode_read(void *session, double seek_seconds, uint8_t *pixels, uint32_t length,
    int width, int height, double *seconds, int *backend, char *message, uint32_t capacity);
NV_API void nv_decode_cancel(void *session);
NV_API void nv_decode_destroy(void *session);

#ifdef __cplusplus
}
#endif
