// Packet interleaving and padding checks adapted from AegiNext native/export/src/export_muxer.cpp (01b30363, GPL-3.0).
#include "encoding.h"
#include <algorithm>
#include <cstdlib>
extern "C" {
#include <libavutil/intreadwrite.h>
#include <libavutil/mem.h>
}

using namespace nv::encode;

namespace
{
bool AcceptsAudio(int container, AVCodecID codec)
{
    if (container == NV_ENCODE_WEBM)
    {
        return codec == AV_CODEC_ID_OPUS || codec == AV_CODEC_ID_VORBIS;
    }
    if (container == NV_ENCODE_MOV)
    {
        return codec == AV_CODEC_ID_AAC || codec == AV_CODEC_ID_PCM_S16LE;
    }
    return codec == AV_CODEC_ID_AAC || codec == AV_CODEC_ID_OPUS;
}

struct AudioTiming
{
    int64_t first = AV_NOPTS_VALUE;
    int64_t end = AV_NOPTS_VALUE;
    int64_t leading = 0;
    int64_t trailing = 0;
    int64_t precision = 1;
    int64_t lastDuration = 0;

    void Record(const AVStream *stream, const AVPacket *packet)
    {
        const auto *parameters = stream->codecpar;
        Require(packet->pts != AV_NOPTS_VALUE && parameters->sample_rate > 0, "Missing audio timestamp or sample rate");
        const AVRational samples{1, parameters->sample_rate};
        size_t size = 0;
        const auto *skip = av_packet_get_side_data(packet, AV_PKT_DATA_SKIP_SAMPLES, &size);
        if (first == AV_NOPTS_VALUE)
        {
            first = av_rescale_q(packet->pts, stream->time_base, samples);
            precision = av_rescale_q_rnd(1, stream->time_base, samples, AV_ROUND_UP);
            leading = std::max<int64_t>(parameters->initial_padding, skip && size >= 10 ? AV_RL32(skip) : 0);
        }
        lastDuration = av_rescale_q(packet->duration, stream->time_base, samples);
        end = av_rescale_q(packet->pts, stream->time_base, samples) + lastDuration;
        // MP4 may express final padding through a shorter packet instead of skip-samples side data.
        trailing = std::max<int64_t>(parameters->trailing_padding, skip && size >= 10 ? AV_RL32(skip + 4) : 0);
        if (lastDuration > 0)
        {
            trailing = std::max(trailing, parameters->frame_size - lastDuration);
        }
    }

    void Verify(const AudioTiming &actual, bool opusInMp4) const
    {
        const auto tolerance = std::max(precision, actual.precision);
        Require(actual.first != AV_NOPTS_VALUE && std::abs(actual.first - first) <= tolerance &&
            std::abs(actual.end - end) <= tolerance, "Muxer changed audio timing");
        // Opus has variable frame sizes. MP4 uses its sample table for the last packet duration,
        // whereas Ogg also reports discarded samples on the packet itself.
        const bool preservedTail = opusInMp4 ? lastDuration == actual.lastDuration :
            std::abs(actual.trailing - trailing) <= tolerance;
        Require(std::abs(actual.leading - leading) <= tolerance && preservedTail,
            "Muxer changed audio priming or discard padding");
    }
};

struct Input
{
    AVFormatContext *format = nullptr;
    AVPacket *packet = av_packet_alloc();
    AVStream *source = nullptr;
    AVStream *target = nullptr;
    int64_t count = 0;
    AudioTiming timing;

    ~Input()
    {
        av_packet_free(&packet);
        avformat_close_input(&format);
    }

    void Open(const char *path, AVIOInterruptCB interrupt)
    {
        format = avformat_alloc_context();
        if (!format || !packet)
        {
            throw std::bad_alloc();
        }
        format->interrupt_callback = interrupt;
        Check(avformat_open_input(&format, path, nullptr, nullptr), "Open mux input");
        Check(avformat_find_stream_info(format, nullptr), "Read mux input streams");
    }

    void CopyStream(const char *path, AVMediaType type, AVFormatContext *output)
    {
        Open(path, output->interrupt_callback);
        for (unsigned i = 0; i < format->nb_streams; ++i)
        {
            if (format->streams[i]->codecpar->codec_type == type)
            {
                source = format->streams[i];
                break;
            }
        }
        Require(source, "Mux input is missing a stream");
        target = avformat_new_stream(output, nullptr);
        if (!target)
        {
            throw std::bad_alloc();
        }
        Check(avcodec_parameters_copy(target->codecpar, source->codecpar), "Copy stream parameters");
        target->codecpar->codec_tag = 0;
        target->time_base = source->time_base;
    }

    bool Next()
    {
        av_packet_unref(packet);
        for (;;)
        {
            const int result = av_read_frame(format, packet);
            if (result == AVERROR_EOF)
            {
                return false;
            }
            Check(result, "Read mux packet");
            if (packet->stream_index == source->index)
            {
                Require(packet->pts != AV_NOPTS_VALUE, "Missing packet timestamp");
                if (packet->dts == AV_NOPTS_VALUE)
                {
                    packet->dts = packet->pts;
                }
                return true;
            }
            av_packet_unref(packet);
        }
    }

    void Write(AVFormatContext *output)
    {
        if (source->codecpar->codec_type == AVMEDIA_TYPE_AUDIO)
        {
            timing.Record(source, packet);
        }
        av_packet_rescale_ts(packet, source->time_base, target->time_base);
        packet->stream_index = target->index;
        packet->pos = -1;
        Check(av_interleaved_write_frame(output, packet), "Write output packet");
        ++count;
    }
};

void VerifyPackets(const char *path, const Input &picture, const Input &audio, const nv_encoder &encoder)
{
    Input result;
    result.Open(path, picture.format->interrupt_callback);
    const auto *video = picture.target;
    const auto *sound = audio.target;
    int64_t frames = 0;
    int64_t packets = 0;
    int64_t previous = AV_NOPTS_VALUE;
    AudioTiming timing;
    for (;;)
    {
        encoder.CheckCancel();
        const auto status = av_read_frame(result.format, result.packet);
        if (status == AVERROR_EOF)
        {
            break;
        }
        Check(status, "Read output packet");
        const auto *stream = result.format->streams[result.packet->stream_index];
        if (stream->index == video->index)
        {
            // Matroska and WebM round each absolute timestamp to their own time base.
            Require(stream->codecpar->codec_id == video->codecpar->codec_id && result.packet->pts > previous &&
                result.packet->pts == av_rescale_q(frames, encoder.codec->time_base, stream->time_base),
                "Muxer changed video codec or frame timestamp");
            previous = result.packet->pts;
            ++frames;
        }
        else if (sound && stream->index == sound->index)
        {
            Require(stream->codecpar->codec_id == sound->codecpar->codec_id &&
                stream->codecpar->sample_rate == sound->codecpar->sample_rate, "Muxer changed audio format");
            timing.Record(stream, result.packet);
            ++packets;
        }
        av_packet_unref(result.packet);
    }
    Require(frames == picture.count, "Muxer changed frame count");
    if (sound)
    {
        // Uncompressed PCM may be split into differently sized packets by the container.
        Require(sound->codecpar->codec_id == AV_CODEC_ID_PCM_S16LE || packets == audio.count,
            "Muxer changed audio packet count");
        audio.timing.Verify(timing, encoder.container == NV_ENCODE_MP4 && sound->codecpar->codec_id == AV_CODEC_ID_OPUS);
    }
}

void SetChapters(AVFormatContext *format, const std::vector<Chapter> &chapters)
{
    if (chapters.empty())
    {
        return;
    }
    format->chapters = static_cast<AVChapter **>(av_calloc(chapters.size(), sizeof(AVChapter *)));
    if (!format->chapters)
    {
        throw std::bad_alloc();
    }
    for (const auto &description : chapters)
    {
        auto *chapter = static_cast<AVChapter *>(av_mallocz(sizeof(AVChapter)));
        if (!chapter)
        {
            throw std::bad_alloc();
        }
        chapter->id = format->nb_chapters;
        format->chapters[format->nb_chapters++] = chapter;
        chapter->time_base = {1, 1000};
        chapter->start = description.start;
        chapter->end = description.end;
        Check(av_dict_set(&chapter->metadata, "title", description.title.c_str(), 0), "Set chapter title");
    }
}
}

void nv_encoder::Mux(const char *outputPath, const char *audioPath)
{
    Output output;
    constexpr const char *CONTAINERS[]{"mp4", "matroska", "webm", "mov"};
    output.Create(outputPath, CONTAINERS[container], cancelled);
    Input picture;
    picture.CopyStream(videoPath.c_str(), AVMEDIA_TYPE_VIDEO, output.format);
    auto *target = picture.target;
    Require(target->codecpar->codec_id == codec->codec_id, "Unexpected compressed codec");
    target->time_base = {1, codec->framerate.num};
    target->avg_frame_rate = target->r_frame_rate = codec->framerate;
    target->sample_aspect_ratio = codec->sample_aspect_ratio;
    target->codecpar->color_range = codec->color_range;
    target->codecpar->color_space = codec->colorspace;
    target->codecpar->color_primaries = codec->color_primaries;
    target->codecpar->color_trc = codec->color_trc;
    if (container == NV_ENCODE_MP4 && codec->codec_id == AV_CODEC_ID_HEVC)
    {
        target->codecpar->codec_tag = MKTAG('h', 'v', 'c', '1');
    }
    if (container == NV_ENCODE_MOV)
    {
        target->codecpar->codec_tag = picture.source->codecpar->codec_tag;
        target->codecpar->alpha_mode = codec->alpha_mode;
    }
    Check(av_dict_set(&target->metadata, "encoder", codec->codec->name, 0), "Set encoder name");

    Input audio;
    if (audioPath)
    {
        audio.CopyStream(audioPath, AVMEDIA_TYPE_AUDIO, output.format);
        const auto audioCodec = audio.target->codecpar->codec_id;
        Require(AcceptsAudio(container, audioCodec) &&
            avformat_query_codec(output.format->oformat, audioCodec, FF_COMPLIANCE_NORMAL) > 0,
            "Incompatible audio codec and container");
    }
    SetChapters(output.format, chapters);
    Dictionary options;
    if (container == NV_ENCODE_MP4 || container == NV_ENCODE_MOV)
    {
        options.Set("movflags", "+faststart+write_colr");
        options.Set("use_editlist", "1");
    }
    output.Begin(outputPath, &options.value);
    Require(av_dict_count(options.value) == 0, "Muxer rejected output options");

    bool hasVideo = picture.Next();
    bool hasAudio = audioPath && audio.Next();
    while (hasVideo || hasAudio)
    {
        CheckCancel();
        if (hasVideo && (!hasAudio || av_compare_ts(picture.packet->dts, picture.source->time_base,
                audio.packet->dts, audio.source->time_base) <= 0))
        {
            Require(av_compare_ts(picture.packet->pts, picture.source->time_base, picture.count,
                codec->time_base) == 0, "Intermediate video changed a frame timestamp");
            picture.packet->duration = av_rescale_q(1, codec->time_base, picture.source->time_base);
            picture.Write(output.format);
            hasVideo = picture.Next();
        }
        else
        {
            audio.Write(output.format);
            hasAudio = audio.Next();
        }
    }
    Require(picture.count == written, "Missing video packets");
    Require(!audioPath || audio.count > 0, "Missing audio packets");
    output.Finish();
    VerifyPackets(outputPath, picture, audio, *this);
}
