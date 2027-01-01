#pragma once
#include "nv_encode.h"

#include <atomic>
#include <chrono>
#include <deque>
#include <memory>
#include <stdexcept>
#include <string>
#include <string_view>
#include <vector>

extern "C" {
#include <libavcodec/avcodec.h>
#include <libavcodec/bsf.h>
#include <libavformat/avformat.h>
#include <libavutil/hwcontext.h>
#include <libavutil/opt.h>
#include <libswscale/swscale.h>
}

namespace nv::encode
{
class Error final : public std::runtime_error
{
public:
    Error(int32_t status, const std::string &message) : std::runtime_error(message), code(status) {}
    int32_t code;
};

inline void Check(int status, const char *operation)
{
    if (status < 0)
    {
        char message[AV_ERROR_MAX_STRING_SIZE]{};
        av_strerror(status, message, sizeof(message));
        throw Error(NV_ENCODE_FAILED, std::string(operation) + ": " + message);
    }
}

inline void Require(bool condition, const char *message)
{
    if (!condition)
    {
        throw Error(NV_ENCODE_INVALID, message);
    }
}

struct Dictionary
{
    AVDictionary *value = nullptr;
    ~Dictionary() { av_dict_free(&value); }
    void Set(const char *key, const char *text) { Check(av_dict_set(&value, key, text, 0), key); }
};

struct Output
{
    AVFormatContext *format = nullptr;
    ~Output();
    void Create(const char *path, const char *container, std::atomic<bool> &cancelled);
    void Begin(const char *path, AVDictionary **options);
    void Finish();
};

struct Chapter
{
    int64_t start;
    int64_t end;
    std::string title;
};

struct CodecDeleter
{
    void operator()(AVCodecContext *context) const { avcodec_free_context(&context); }
};
using Codec = std::unique_ptr<AVCodecContext, CodecDeleter>;

struct FrameDeleter
{
    void operator()(AVFrame *frame) const { av_frame_free(&frame); }
};

struct GpuConverter
{
    virtual ~GpuConverter() = default;
    virtual void Convert(void *texture, AVFrame *frame) = 0;
    virtual void Wait() = 0;
};

std::unique_ptr<GpuConverter> CreateGpuConverter(void *device, AVCodecContext *codec, std::string_view backend);
#if defined(_WIN32)
void FilterGpuEncoders(void *device, std::vector<const char *> &candidates);
void BindIntelSession(void *device, uint32_t deviceId, AVCodecContext *codec);
void OpenIntelUploadSession(AVCodecContext *codec);
#endif
int Interrupt(void *opaque);
Codec OpenCodec(const nv_encode_config &config, std::string &failures, void *device,
    std::unique_ptr<GpuConverter> &converter);
}

struct nv_encoder
{
    std::chrono::steady_clock::time_point firstPacket{};
    std::atomic<bool> cancelled{false};
    std::unique_ptr<nv::encode::GpuConverter> converter;
    std::deque<std::unique_ptr<AVFrame, nv::encode::FrameDeleter>> inFlight;
    nv::encode::Codec codec;
    nv::encode::Output video;
    AVFrame *frame = nullptr;
    AVFrame *staging = nullptr;
    AVPacket *packet = nullptr;
    AVBSFContext *colorMetadata = nullptr;
    SwsContext *scale = nullptr;
    std::vector<nv::encode::Chapter> chapters;
    std::string videoPath;
    std::string fallback;
    int32_t container = NV_ENCODE_MP4;
    char error[2048]{};
    int64_t submitted = 0;
    int64_t written = 0;
    bool finished = false;
    bool pendingConversion = false;
    bool retainFrames = false;

    ~nv_encoder();
    void Open(const nv_encode_config &config, const char *path, void *device);
    void SetFrameProperties();
    void Push(const uint8_t *pixels, uint64_t length, int32_t stride, int64_t index);
    void PushGpu(void *texture, int64_t index, bool queued);
    void FinishConversion();
    void DiscardConversion() noexcept;
    void Submit(int64_t index);
    void Receive(bool draining);
    void Mux(const char *outputPath, const char *audioPath);
    void CheckCancel() const;
};
