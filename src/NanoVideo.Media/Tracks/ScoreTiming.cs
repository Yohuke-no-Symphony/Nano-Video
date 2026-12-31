using NanoVideo.Core.Projects;
using NanoVideo.Core.Assets;
using NanoVideo.Localization;

namespace NanoVideo.Media;

// Use one clock for MIDI and editable event scores. A meter change starts a new bar, even mid-measure.
internal sealed class ScoreTiming
{
    private readonly int division;
    private readonly EventTempo[] tempos;
    private readonly EventMeter[] meters;
    private readonly VideoTime[] times;
    private readonly int[] numbers;

    internal ScoreTiming(int division, VideoTime offset, EventTempo[] tempos, EventMeter[] meters)
    {
        this.division = division;
        this.tempos = tempos;
        this.meters = meters;
        times = new VideoTime[tempos.Length];
        times[0] = offset;
        for (var i = 1; i < times.Length; i++)
        {
            times[i] = ToTime(tempos[i].Tick, i - 1);
        }
        numbers = new int[meters.Length];
        numbers[0] = 1;
        for (var i = 1; i < meters.Length; i++)
        {
            var previous = meters[i - 1];
            var bars = (meters[i].Tick - previous.Tick) / BeatTicks(previous) / previous.Numerator;
            numbers[i] = checked(numbers[i - 1] + (int)Math.Ceiling(bars));
        }
    }

    internal IEnumerable<MidiBar> Grid(double endTick, bool bars, int? count = null)
    {
        for (var i = 0; i < meters.Length; i++)
        {
            var meter = meters[i];
            var end = i + 1 < meters.Length ? meters[i + 1].Tick : count.HasValue ? double.PositiveInfinity : endTick;
            var step = BeatTicks(meter) * (bars ? meter.Numerator : 1);
            var length = count.HasValue ? Math.Min(count.Value - numbers[i] + 1d, Math.Ceiling((end - meter.Tick) / step))
                : Math.Ceiling((end - meter.Tick) / step);
            if (length > Array.MaxLength)
            {
                throw new InvalidDataException(LanguageCatalog.Get("EventScoreInvalidTiming"));
            }
            for (var j = 0; j < length; j++)
            {
                var time = TimeAt(meter.Tick + j * step);
                yield return new(time, checked(numbers[i] + j), meter.Numerator, meter.Denominator);
            }
        }
    }

    internal double TickAt(VideoTime seconds)
    {
        var i = Math.Max(0, Find(times, seconds, static t => t));
        var tempo = tempos[i];
        var tick = tempo.Tick + (seconds - times[i]).TotalSeconds * division * 1000000d / tempo.MicrosecondsPerQuarter;
        return Math.Abs(tick - Math.Round(tick)) < 1e-7 ? Math.Round(tick) : tick;
    }

    internal MidiPosition PositionAt(VideoTime seconds)
    {
        if (!double.IsFinite(seconds))
        {
            throw new ArgumentOutOfRangeException(nameof(seconds));
        }
        var bpm = 60000000d / tempos[Math.Max(0, Find(times, seconds, static t => t))].MicrosecondsPerQuarter;
        if (seconds < times[0])
        {
            return new(0, 0, bpm, meters[0].Numerator, meters[0].Denominator);
        }
        var tick = TickAt(seconds);
        var i = Find(meters, tick, static m => m.Tick);
        var meter = meters[i];
        var beats = checked((long)Math.Floor((tick - meter.Tick) / BeatTicks(meter)));
        return new(checked(numbers[i] + (int)(beats / meter.Numerator)), (int)(beats % meter.Numerator) + 1,
            bpm, meter.Numerator, meter.Denominator);
    }

    internal VideoTime TimeAt(double tick) => ToTime(tick, Find(tempos, tick, static t => t.Tick));

    private double BeatTicks(EventMeter meter) => 4d * division / meter.Denominator;

    private VideoTime ToTime(double tick, int i) =>
        times[i] + (tick - tempos[i].Tick) * tempos[i].MicrosecondsPerQuarter / (division * 1000000d);

    private static int Find<T>(T[] entries, double target, Func<T, double> selector)
    {
        var low = 0;
        var high = entries.Length;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (selector(entries[middle]) <= target)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }
        return low - 1;
    }
}
