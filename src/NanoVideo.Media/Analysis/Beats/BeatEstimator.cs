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

        // 到达同一起音的不同局部速度分别保留，允许变速。间隔内缺失一到三拍时，
        // 同时比较“维持速度并补拍”和“改变速度”的证据，不强制把全曲锁在一个 BPM。
        var paths = new List<BeatLink>[events.Count];
        BeatLink? best = null;
        for (var end = 0; end < events.Count; end++)
        {
            token.ThrowIfCancellationRequested();
            var candidates = paths[end] = [];
            var highest = double.NegativeInfinity;
            if (end > 0 && end + 1 < events.Count)
            {
                // 长停顿后允许重新起拍。保留前一段的已知时间，停顿不计入均速且不凭空补满拍点。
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
            // 未来转移的最大代价有上界，低于此分差的路径无法胜出。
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
            points.Select(sample => sample / (double)RATE).ToArray(), Math.Clamp(confidence, 0, 1));
    }
}
