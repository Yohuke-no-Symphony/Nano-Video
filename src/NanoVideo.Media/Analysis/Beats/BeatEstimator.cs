using NanoVideo.Core.Projects;

namespace NanoVideo.Media;

internal static partial class BeatEstimator
{
    private const double SAMPLES_PER_MINUTE = RATE * 60d;
    private const int MAX_INTERVALS = 4;
    private const double MAX_TEMPO_COST = 1.4;

    internal static BeatMap Analyze(TimelineAudioSource source, BeatAnalysisOptions options, CancellationToken token)
    {
        var minimum = SAMPLES_PER_MINUTE / options.MaximumBpm;
        var maximum = SAMPLES_PER_MINUTE / options.MinimumBpm;
        var events = Onsets(source, minimum, token);
        if (events.Count < 2)
        {
            return BeatMap.Empty;
        }

        // Keep alternative local tempos at each onset. For gaps of one to three beats,
        // weigh interpolated beats against tempo changes so the track can vary in tempo.
        var paths = new List<BeatLink>[events.Count];
        BeatLink? best = null;
        for (var end = 0; end < events.Count; end++)
        {
            token.ThrowIfCancellationRequested();
            var candidates = paths[end] = [];
            var highest = double.NegativeInfinity;
            if (end > 0 && end + 1 < events.Count)
            {
                // Allow a fresh downbeat after long pauses. Preserve prior timings and exclude the pause from both tempo and beat interpolation.
                var gap = events[end].Sample - events[end - 1].Sample;
                foreach (var path in paths[end - 1])
                {
                    if (path.Intervals > 0 && gap > MAX_INTERVALS * (path.Period + WINDOW))
                    {
                        var score = path.Score + Reward(events[end]) - MAX_TEMPO_COST;
                        candidates.Add(new(end - 1, end, 0, path.Period, score, path));
                        highest = Math.Max(highest, score);
                    }
                }
            }
            for (var start = end - 1; start >= 0; start--)
            {
                var delta = events[end].Sample - events[start].Sample;
                if (delta > (maximum + WINDOW) * MAX_INTERVALS)
                {
                    break;
                }
                for (var count = 1; count <= MAX_INTERVALS; count++)
                {
                    var period = delta / (double)count;
                    if (period < minimum - WINDOW || period > maximum + WINDOW)
                    {
                        continue;
                    }
                    var score = Reward(events[start]);
                    BeatLink? previous = null;
                    foreach (var path in paths[start])
                    {
                        var change = path.Intervals == 0 ? 0 : Math.Abs(Math.Log2(period / path.Period));
                        var value = path.Score - Math.Min(MAX_TEMPO_COST, 3 * change);
                        if (value > score)
                        {
                            previous = path;
                            score = value;
                        }
                    }
                    score += Reward(events[end]) - .35 * (count - 1);
                    var candidate = new BeatLink(start, end, count, period, score, previous);
                    candidates.Add(candidate);
                    highest = Math.Max(highest, score);
                    if (best == null || score > best.Score)
                    {
                        best = candidate;
                    }
                }
            }
            // A path trailing by more than the maximum future transition cost cannot win.
            candidates.RemoveAll(path => path.Score < highest - MAX_TEMPO_COST);
        }
        return best is null ? BeatMap.Empty : BuildMap(best, events, options);
    }

    private static double Reward(BeatOnset onset) => 1.7 * onset.Strength - .7;

    private static BeatMap BuildMap(BeatLink best, List<BeatOnset> events, BeatAnalysisOptions options)
    {
        var links = new Stack<BeatLink>();
        for (var cursor = best; cursor != null; cursor = cursor.Previous)
        {
            links.Push(cursor);
        }
        var first = events[links.Peek().First];
        var support = first.Strength;
        var stable = 0;
        var samples = 0L;
        var intervals = 0;
        var points = new List<long> { first.Sample };
        foreach (var link in links)
        {
            var onset = events[link.Last];
            support += onset.Strength;
            if (link.Intervals == 0)
            {
                points.Add(onset.Sample);
                continue;
            }
            if (link.Previous is { Intervals: > 0 } previous && Math.Abs(Math.Log2(previous.Period / link.Period)) < .1)
            {
                stable++;
            }
            var start = events[link.First].Sample;
            samples += onset.Sample - start;
            intervals += link.Intervals;
            for (var i = 1; i < link.Intervals; i++)
            {
                points.Add(start + (long)Math.Round(link.Period * i));
            }
            points.Add(onset.Sample);
        }
        var bpm = SAMPLES_PER_MINUTE * intervals / samples;
        var evidence = Math.Min(1, (links.Count - 1) / 5d);
        var consistency = stable / (double)Math.Max(1, links.Count - 1);
        var observed = (links.Count + 1d) / points.Count;
        var coverage = support / events.Sum(onset => onset.Strength);
        var confidence = evidence * consistency * Math.Sqrt(observed) * (.2 + .8 * coverage);
        return new(Math.Clamp(bpm, options.MinimumBpm, options.MaximumBpm),
            points.Select(sample => VideoTime.FromSamples(sample, RATE)).ToArray(), Math.Clamp(confidence, 0, 1));
    }
}
