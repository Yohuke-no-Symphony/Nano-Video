// MP4 packet interleaving adapted from AegiNext native/export/src/export_muxer.cpp (dc09609d, GPL-3.0).
#include "encoding.h"
extern "C" {
#include <libavutil/mem.h>
}

using namespace nv::encode;

namespace
{
struct Input
{
    AVFormatContext *format = nullptr;
    AVPacket *packet = av_packet_alloc();
    AVStream *source = nullptr;
    AVStream *target = nullptr;
    int64_t count = 0;

    ~Input()
    {
        av_packet_free(&packet);
        avformat_close_input(&format);
    }

    void Open(const char *path, AVMediaType type, AVFormatContext *output)
    {
        format = avformat_alloc_context();
        if (!format || !packet)
        {
            throw std::bad_alloc();
        }
        format->interrupt_callback = output->interrupt_callback;
        Check(avformat_open_input(&format, path, nullptr, nullptr), "Open mux input");
        Check(avformat_find_stream_info(format, nullptr), "Read mux input streams");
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
        av_packet_rescale_ts(packet, source->time_base, target->time_base);
        packet->stream_index = target->index;
        packet->pos = -1;
        Check(av_interleaved_write_frame(output, packet), "Write MP4 packet");
        ++count;
    }
};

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
    output.Create(outputPath, "mp4", cancelled);
    Input picture;
    picture.Open(videoPath.c_str(), AVMEDIA_TYPE_VIDEO, output.format);
    auto *target = picture.target;
    Require(target->codecpar->codec_id == codec->codec_id, "Unexpected compressed codec");
    target->time_base = {1, codec->framerate.num};
    target->avg_frame_rate = target->r_frame_rate = codec->framerate;
    target->sample_aspect_ratio = codec->sample_aspect_ratio;
    target->codecpar->color_range = codec->color_range;
    target->codecpar->color_space = codec->colorspace;
    target->codecpar->color_primaries = codec->color_primaries;
    target->codecpar->color_trc = codec->color_trc;
    if (codec->codec_id == AV_CODEC_ID_HEVC)
    {
        target->codecpar->codec_tag = MKTAG('h', 'v', 'c', '1');
    }
    Check(av_dict_set(&target->metadata, "encoder", codec->codec->name, 0), "Set encoder name");

    Input audio;
    if (audioPath)
    {
        audio.Open(audioPath, AVMEDIA_TYPE_AUDIO, output.format);
        Require(audio.target->codecpar->codec_id == AV_CODEC_ID_AAC, "Expected AAC audio for MP4");
    }
    SetChapters(output.format, chapters);
    Dictionary options;
    options.Set("movflags", "+faststart+write_colr");
    options.Set("use_editlist", "1");
    output.Begin(outputPath, &options.value);
    Require(av_dict_count(options.value) == 0, "MP4 muxer rejected output options");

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
}
