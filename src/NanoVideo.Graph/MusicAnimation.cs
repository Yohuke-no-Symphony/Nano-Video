using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Graph;

internal static class MusicAnimation
{
    internal static void SpectrumBand(FlowStep step)
    {
        var series = step.Input("series", Array.Empty<float>());
        var start = Math.Clamp(step.Number("start"), 0, 1) * series.Length;
        var end = Math.Clamp(step.Number("end"), 0, 1) * series.Length;
        if (end <= start)
        {
            step.Set("rms", 0d);
            step.Set("peak", 0d);
            return;
        }
        var peak = 0d;
        var sum = 0d;
        for (var i = (int)start; i < end; i++)
        {
            var magnitude = Math.Abs((double)series[i]);
            var overlap = Math.Min(i + 1, end) - Math.Max(i, start);
            sum += magnitude * magnitude * overlap;
            peak = Math.Max(peak, magnitude);
        }
        step.Set("rms", Math.Sqrt(sum / (end - start)));
        step.Set("peak", peak);
    }

    internal static void Beat(FlowStep step, VideoTime seconds)
    {
        var bpm = step.Number("bpm");
        if (bpm <= 0)
        {
            throw new InvalidDataException(LanguageCatalog.Get("GraphInvalidBpm"));
        }
        var beats = SnapCycle((Clock(step, "seconds", seconds) - step.Number("offset")) * bpm / 60);
        var index = Math.Floor(beats);
        step.Set("beats", beats);
        step.Set("index", index);
        step.Set("phase", beats - index);
    }

    internal static void Oscillator(FlowStep step, VideoTime seconds)
    {
        var cycles = SnapCycle(Clock(step, "seconds", seconds) * step.Number("frequency") + step.Number("shift"));
        var phase = cycles - Math.Floor(cycles);
        step.Set("phase", phase);
        step.Set("sine", .5 + .5 * Math.Sin(Math.Tau * phase));
        step.Set("triangle", 1 - Math.Abs(2 * phase - 1));
        step.Set("square", phase < .5 ? 1d : 0d);
    }

    internal static void Pulse(FlowStep step, VideoTime seconds)
    {
        var cycles = SnapCycle(Clock(step, "phase", seconds));
        var phase = cycles - Math.Floor(cycles);
        var width = Math.Clamp(step.Number("width"), 0, 1);
        var attack = Math.Clamp(step.Number("attack"), 0, 1);
        var active = phase < width;
        var value = 0d;
        if (active)
        {
            var progress = phase / width;
            value = progress < attack ? progress / attack : (1 - progress) / (1 - attack);
        }
        step.Set("gate", active ? 1d : 0d);
        step.Set("value", value);
    }

    private static double Clock(FlowStep step, string port, VideoTime seconds) =>
        step.Connected(port) || step.Node.Settings.ContainsKey(port) ? step.Number(port) : seconds;

    private static double SnapCycle(double cycles)
    {
        var nearest = Math.Round(cycles);
        var scale = Math.Max(1, Math.Abs(cycles));
        var tolerance = 4 * (Math.BitIncrement(scale) - scale);
        return Math.Abs(cycles - nearest) <= tolerance ? nearest : cycles;
    }
}
