#include "nv_media.h"
#include "nv_ffmpeg_versions.h"
extern "C" {
#include <libavcodec/avcodec.h>
#include <libavformat/avformat.h>
#include <libavutil/avutil.h>
#include <libswresample/swresample.h>
#include <libswscale/swscale.h>
}

static_assert(LIBAVUTIL_VERSION_INT == NV_AVUTIL);
static_assert(LIBAVCODEC_VERSION_INT == NV_AVCODEC);
static_assert(LIBAVFORMAT_VERSION_INT == NV_AVFORMAT);
static_assert(LIBSWSCALE_VERSION_INT == NV_SWSCALE);
static_assert(LIBSWRESAMPLE_VERSION_INT == NV_SWRESAMPLE);

uint32_t nv_media_abi_version(void)
{
    return 1;
}

int32_t nv_media_check_runtime(void)
{
    return avutil_version() == NV_AVUTIL && avcodec_version() == NV_AVCODEC &&
        avformat_version() == NV_AVFORMAT && swscale_version() == NV_SWSCALE &&
        swresample_version() == NV_SWRESAMPLE ? 0 : -1;
}
