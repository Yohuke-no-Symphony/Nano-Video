using NanoVideo.Core.Projects;
using NanoVideo.Media;

namespace NanoVideo.Pipeline;

// Stores envelope checkpoints on the source audio sample grid. Each position uses a consistent checkpoint so reverse playback and seeks are independent of the previous frame.
internal sealed class MusicEnvelope
{
    private const int STRIDE = 64;
    private const double STEP = TimelineAudioBlock.HOP / (double)AudioMix.SAMPLE_RATE;
    private readonly Func<double, double> raw;
    private readonly double[] checkpoints;
    private readonly double attack;
    private readonly double release;
    private readonly double up;
    private readonly double down;

    internal MusicEnvelope(Func<double, double> raw, VideoTime duration, MusicRequest request, CancellationToken token)
    {
        this.raw = raw;
        attack = request.Attack;
        release = request.Release;
        up = Coefficient(STEP, attack);
        down = Coefficient(STEP, release);
        var count = checked((int)Math.Ceiling(duration / STEP));
        checkpoints = new double[count / STRIDE + 1];
        var value = 0d;
        for (var i = 0; i < count; i++)
        {
            if (i % STRIDE == 0)
            {
                token.ThrowIfCancellationRequested();
                checkpoints[i / STRIDE] = value;
            }
            value = Next(value, raw(i * STEP));
        }
        if (count % STRIDE == 0)
        {
            checkpoints[^1] = value;
        }
    }

    internal double At(double seconds)
    {
        var index = (int)Math.Floor(Math.BitIncrement(seconds / STEP));
        var block = index / STRIDE;
        var value = checkpoints[block];
        for (var i = block * STRIDE; i < index; i++)
        {
            value = Next(value, raw(i * STEP));
        }
        var target = raw(seconds);
        var duration = target > value ? attack : release;
        return double.Lerp(value, target, Coefficient(Math.Max(0, seconds - index * STEP), duration));
    }

    private double Next(double value, double target) => double.Lerp(value, target, target > value ? up : down);

    private static double Coefficient(VideoTime seconds, VideoTime duration) => duration == 0 ? 1 : 1 - Math.Exp(-seconds / duration);
}
