using System.Buffers;

namespace NanoVideo.Media;

internal static partial class BeatEstimator
{
    private const int RATE = AudioMix.SAMPLE_RATE;
    private const int WINDOW = RATE / 200;

    // Combine stereo power and bass onsets in 5 ms windows, then locate the rising edge in the original samples.
    // Analyze channels separately to preserve transients with opposite phase during beat detection.
    private static List<BeatOnset> Onsets(TimelineAudioSource source, double minimumPeriod, CancellationToken token)
    {
        var events = new List<BeatOnset>();
        var lowPass = 1 - Math.Exp(-Math.Tau * 180 / RATE);
        var separation = Math.Min(RATE * .07, minimumPeriod / 3);
        double average = 0, previous = 0, bassAverage = 0, bassPrevious = 0, lowLeft = 0, lowRight = 0;
        var buffer = ArrayPool<float>.Shared.Rent(RATE * 2);
        try
        {
            for (long start = 0; start < source.SampleCount; start += RATE)
            {
                token.ThrowIfCancellationRequested();
                var frames = (int)Math.Min(RATE, source.SampleCount - start);
                source.ReadSamples(start, buffer.AsSpan(0, frames * 2));
                for (var frame = 0; frame < frames; frame += WINDOW)
                {
                    var count = Math.Min(WINDOW, frames - frame);
                    var block = buffer.AsSpan(frame * 2, count * 2);
                    double power = 0, bassPower = 0, peak = 0;
                    for (var i = 0; i < block.Length; i += 2)
                    {
                        var left = (double)block[i];
                        var right = (double)block[i + 1];
                        lowLeft += lowPass * (left - lowLeft);
                        lowRight += lowPass * (right - lowRight);
                        power += left * left + right * right;
                        bassPower += lowLeft * lowLeft + lowRight * lowRight;
                        peak = Math.Max(peak, Math.Max(Math.Abs(left), Math.Abs(right)));
                    }
                    var level = Math.Sqrt(power / block.Length);
                    var bass = Math.Sqrt(bassPower / block.Length);
                    var rise = Math.Max(0, level - Math.Max(average * 1.25, previous * 1.12));
                    var bassRise = Math.Max(0, bass - Math.Max(bassAverage * 1.5, bassPrevious * 1.25));
                    var strength = rise + .8 * bassRise;
                    if (peak > 0 && strength > 1e-6 && (rise > 0 || bassRise > .2 * level))
                    {
                        var threshold = Math.Clamp(average * 2, peak * .06, peak * .8);
                        var index = 0;
                        while (index < block.Length && Math.Abs(block[index]) < threshold)
                        {
                            index++;
                        }
                        var sample = start + frame + index / 2;
                        if (events.Count == 0 || sample - events[^1].Sample >= separation)
                        {
                            events.Add(new(sample, strength));
                        }
                        else if (strength > events[^1].Strength)
                        {
                            var last = events[^1];
                            var leading = strength > last.Strength * 8 && sample - last.Sample > WINDOW * 2
                                ? sample : last.Sample;
                            events[^1] = new(leading, strength);
                        }
                    }
                    previous = level;
                    bassPrevious = bass;
                    average += (level - average) * .10;
                    bassAverage += (bass - bassAverage) * .10;
                }
            }
        }
        finally
        {
            ArrayPool<float>.Shared.Return(buffer);
        }
        if (events.Count < 2)
        {
            return events;
        }
        // Normalize against typical strong onsets so an isolated spike cannot hide other beats.
        var strengths = events.Select(onset => onset.Strength).Order().ToArray();
        var reference = strengths[(int)((strengths.Length - 1) * .8)];
        events.RemoveAll(onset => onset.Strength < reference * .04);
        for (var index = 0; index < events.Count; index++)
        {
            var onset = events[index];
            events[index] = onset with { Strength = Math.Min(1, onset.Strength / reference) };
        }
        return events;
    }
}
