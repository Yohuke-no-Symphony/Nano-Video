// SPDX-License-Identifier: GPL-3.0-only
// Adapted for NanoVideo from AegiNext shared/hardware_decode_policy.h at dc09609d4965.
#pragma once
extern "C"
{
#include <libavcodec/avcodec.h>
#include <libavutil/hwcontext.h>
}
namespace nanovideo::media
{
const AVCodec *FindHardwareDecoder(AVCodecID codec, AVHWDeviceType device, AVPixelFormat format) noexcept;
const char *HardwareReadbackFailure(AVPixelFormat source, AVPixelFormat output) noexcept;
bool HardwareReadbackAlphaIsOpaque(const AVFrame *frame) noexcept;
bool IsHardwareSetupFailure(int result) noexcept;
#ifdef _WIN32
int CreateVulkanHardwareDevice(AVBufferRef **device);
#endif
}
