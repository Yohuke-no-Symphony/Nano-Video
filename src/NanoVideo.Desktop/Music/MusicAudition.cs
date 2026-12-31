using NanoVideo.Core.Projects;
using NanoVideo.Media;

namespace NanoVideo.Desktop.Music;

internal sealed class MusicAudition(TimelineAudioSource? source, BeatMap? clicks)
{
    private const int RATE = AudioMix.SAMPLE_RATE;
    private const int LENGTH = RATE / 64;
    private static readonly float[] click = Enumerable.Range(0, LENGTH).Select(sample =>
        (float)(.32 * Math.Cos(Math.Tau * 1420 * sample / RATE) * Math.Exp(-7d * sample / LENGTH))).ToArray();

    public void Read(long firstSample, Span<float> stereo)
    {
        if (source is null)
        {
            stereo.Clear();
        }
        else
        {
            source.ReadSamples(firstSample, stereo);
        }
        if (clicks is not { Points.Length: > 0 })
        {
            return;
        }
        // Search one click length before the block to preserve the previous beat's tail across seeks and block boundaries.
        var index = Array.BinarySearch(clicks.Points, VideoTime.FromSamples(firstSample - LENGTH, RATE));
        var frames = stereo.Length / 2;
        for (var i = index < 0 ? ~index : index; i < clicks.Points.Length; i++)
        {
            var start = (long)Math.Round(clicks.Points[i] * RATE) - firstSample;
            if (start >= frames)
            {
                break;
            }
            for (var sample = Math.Max(0, (int)-start); sample < LENGTH && start + sample < frames; sample++)
            {
                var channel = ((int)start + sample) * 2;
                stereo[channel] = Math.Clamp(stereo[channel] + click[sample], -1, 1);
                stereo[channel + 1] = Math.Clamp(stereo[channel + 1] + click[sample], -1, 1);
            }
        }
    }
}
