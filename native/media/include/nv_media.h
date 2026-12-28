#pragma once
#include <stdint.h>

#if defined(_WIN32)
#  if defined(NV_MEDIA_BUILD)
#    define NV_API __declspec(dllexport)
#  else
#    define NV_API __declspec(dllimport)
#  endif
#else
#  define NV_API __attribute__((visibility("default")))
#endif

#ifdef __cplusplus
extern "C" {
#endif

NV_API uint32_t nv_media_abi_version(void);
NV_API int32_t nv_media_check_runtime(void);

#ifdef __cplusplus
}
#endif
