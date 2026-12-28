// SPDX-License-Identifier: GPL-3.0-only
// Adapted for NanoVideo from AegiNext audio/src/audio_output.h at dc09609d4965.
#pragma once
#include "nv_audio.h"
typedef struct nv_audio_clock_snapshot
{
    uint32_t size;
    uint32_t quality;
    int64_t played_frames;
    uint64_t host_timestamp;
    uint64_t host_frequency;
    uint64_t epoch;
    int32_t queued_frames;
    int32_t sample_rate;
    int32_t channels;
    int32_t backend;
    char device_id[512];
} nv_audio_clock_snapshot;

#include <memory>

class AudioOutput
{
public:
    virtual ~AudioOutput() = default;
    virtual void write(const float *samples, int frames) = 0;
    virtual void pause(bool paused) = 0;
    virtual void clear() = 0;
    virtual void gain(float gain) = 0;
    virtual float gain() = 0;
    virtual nv_audio_clock_snapshot snapshot() = 0;
    virtual int latency() const = 0;
};

std::unique_ptr<AudioOutput> create_system_audio_output();
