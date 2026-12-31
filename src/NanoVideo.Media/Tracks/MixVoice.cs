using System.Runtime.InteropServices;
using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Media;

internal sealed class MixVoice(Clip clip, Track[] hierarchy, FileStream pcm, string? path, double audioOffset)
{
    private const int FRAME_BYTES = 2 * sizeof(float);
    private readonly long length = pcm.Length / FRAME_BYTES;
    private readonly long start = (long)Math.Ceiling(Math.BitDecrement(clip.Start * AudioMix.SAMPLE_RATE));
    private readonly long end = EndSample(clip);

    private static long EndSample(Clip item)
    {
        // Audio can outlast the video. Trim it at the source out point before extending a short clip with a still frame.
        VideoTime endTime = item.ExtendSource && item.SourceDuration is { } duration
            ? Math.Min(item.End, item.Start + Math.Max(0, duration - item.SourceIn) / item.Speed)
            : item.End;
        return (long)Math.Ceiling(Math.BitDecrement(endTime * AudioMix.SAMPLE_RATE));
    }

    internal string? DirectSource(double duration)
    {
        return clip is { ExtendSource: false, Start.TotalSeconds: 0, SourceIn.TotalSeconds: 0, Speed: 1, Volume: 1,
                FadeIn.TotalSeconds: 0, FadeOut.TotalSeconds: 0, Curves.Length: 0 } &&
            hierarchy.All(t => t is { Volume: 1, Curves.Length: 0 }) &&
            Math.Abs(clip.Duration - duration) < 1d / AudioMix.SAMPLE_RATE &&
            Math.Abs(length - duration * AudioMix.SAMPLE_RATE) < 1 ? path : null;
    }

    internal void Add(long first, Span<float> stereo, Span<float> buffer)
    {
        var last = Math.Min(end, first + stereo.Length / 2);
        var window = -1L;
        var windowEnd = -1L;
        for (var sample = Math.Max(first, start); sample < last; sample++)
        {
            var time = (double)sample / AudioMix.SAMPLE_RATE;
            var position = (clip.SourceTime(time).TotalSeconds - audioOffset) * AudioMix.SAMPLE_RATE;
            if (position < 0 || position >= length)
            {
                continue;
            }
            var index = (long)position;
            if (index < window || index + 1 >= windowEnd && windowEnd != length)
            {
                window = index;
                var frames = (int)Math.Min(length - index, buffer.Length / 2);
                Read(index, buffer[..(frames * 2)]);
                windowEnd = index + frames;
            }
            var gain = (float)Gain(time);
            var fraction = (float)(position - index);
            var current = (int)(index - window) * 2;
            var next = index + 1 == length ? current : current + 2;
            var output = (int)(sample - first) * 2;
            stereo[output] += float.Lerp(buffer[current], buffer[next], fraction) * gain;
            stereo[output + 1] += float.Lerp(buffer[current + 1], buffer[next + 1], fraction) * gain;
        }
    }

    private double Gain(double time)
    {
        var local = time - clip.Start;
        var gain = AnimationCurve.Sample(clip.Curves, nameof(Clip.Volume), local, clip.Volume);
        var elapsed = local + clip.LocalOffset;
        if (clip.FadeIn > 0)
        {
            gain *= Math.Clamp(elapsed / clip.FadeIn, 0, 1);
        }
        if (clip.FadeOut > 0)
        {
            gain *= Math.Clamp(((clip.LocalDuration ?? clip.Duration) - elapsed) / clip.FadeOut, 0, 1);
        }
        foreach (var track in hierarchy)
        {
            gain *= AnimationCurve.Sample(track.Curves, nameof(Track.Volume), time, track.Volume);
        }
        return gain;
    }

    private void Read(long index, Span<float> samples)
    {
        var bytes = MemoryMarshal.AsBytes(samples);
        var offset = index * FRAME_BYTES;
        while (!bytes.IsEmpty)
        {
            var count = RandomAccess.Read(pcm.SafeFileHandle, bytes, offset);
            if (count == 0)
            {
                throw new EndOfStreamException(LanguageCatalog.Get("MediaStereoCacheTruncated"));
            }
            offset += count;
            bytes = bytes[count..];
        }
    }
}
