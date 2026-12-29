using System.Text.Json.Serialization;

namespace NanoVideo.Core.Projects;

/// <summary>以音轨自身的起始采样为零点。拍点采用秒数，变速或校正后的实际间隔优先于标称速度。</summary>
public sealed record BeatMap(double Bpm, double[] Points, double Confidence = 1)
{
    public static BeatMap Empty => new(0, [], 0);

    [JsonIgnore]
    public double FirstBeatSeconds => Points.Length == 0 ? 0 : Points[0];

    [JsonIgnore]
    public bool IsReliable => Points is { Length: >= 2 } && Confidence >= .65 && IsValid;

    [JsonIgnore]
    public bool IsValid
    {
        get
        {
            if (!double.IsFinite(Bpm) || Bpm < 0 || Points == null || !double.IsFinite(Confidence) ||
                Confidence is < 0 or > 1 || (Points.Length >= 2 && Bpm <= 0))
            {
                return false;
            }
            var previous = double.NegativeInfinity;
            foreach (var point in Points)
            {
                if (!double.IsFinite(point) || point < 0 || point <= previous)
                {
                    return false;
                }
                previous = point;
            }
            return true;
        }
    }

    public static BeatMap Manual(double bpm, double firstBeatSeconds, double durationSeconds)
    {
        ValidateTime(firstBeatSeconds);
        ValidateTime(durationSeconds);
        if (!double.IsFinite(bpm) || bpm <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(bpm));
        }
        if (firstBeatSeconds >= durationSeconds)
        {
            return Empty;
        }
        var count = (durationSeconds - firstBeatSeconds) * bpm / 60;
        if (count > Array.MaxLength)
        {
            throw new ArgumentOutOfRangeException(nameof(bpm));
        }
        var points = new List<double>((int)Math.Ceiling(count));
        for (var i = 0; i < count; i++)
        {
            var position = firstBeatSeconds + i * 60d / bpm;
            if (position >= durationSeconds)
            {
                break;
            }
            points.Add(position);
        }
        return new(bpm, [.. points]);
    }

    /// <summary>半速保留首拍开始的隔拍。倍速在现有拍点之间插入中点，保留局部节奏变化。</summary>
    public BeatMap ScaleTempo(double factor, double durationSeconds)
    {
        ValidateTime(durationSeconds);
        if (factor is not (.5 or 2))
        {
            throw new ArgumentOutOfRangeException(nameof(factor));
        }
        var points = new List<double>();
        for (var i = 0; i < Points.Length && Points[i] < durationSeconds; i += factor == .5 ? 2 : 1)
        {
            var start = Points[i];
            points.Add(start);
            if (factor == 2)
            {
                var interval = i + 1 < Points.Length ? Points[i + 1] - start :
                    i > 0 ? start - Points[i - 1] : Bpm > 0 ? 60 / Bpm : 0;
                var middle = start + interval * .5;
                if (middle > start && middle < durationSeconds)
                {
                    points.Add(middle);
                }
            }
        }
        return points.Count == 0 ? Empty : this with { Bpm = Bpm * factor, Points = [.. points] };
    }

    public BeatMap SetFirst(double seconds, double durationSeconds)
    {
        ValidateTime(seconds);
        ValidateTime(durationSeconds);
        if (seconds >= durationSeconds || Points.Length == 0)
        {
            return this;
        }
        var points = Points.Select(point => seconds + (point - FirstBeatSeconds)).TakeWhile(t => t < durationSeconds);
        return this with { Points = [.. points] };
    }

    public BeatMap Add(double seconds)
    {
        ValidateTime(seconds);
        var position = Array.BinarySearch(Points, seconds);
        if (position >= 0)
        {
            return this;
        }
        var index = ~position;
        double[] points = [.. Points.AsSpan(0, index), seconds, .. Points.AsSpan(index)];
        var bpm = Bpm == 0 && points.Length >= 2 ? 60 / (points[1] - points[0]) : Bpm;
        return this with { Bpm = bpm, Points = points, Confidence = Points.Length == 0 ? 1 : Confidence };
    }

    public BeatMap Move(int index, double seconds)
    {
        ValidateIndex(index);
        ValidateTime(seconds);
        if (Array.BinarySearch(Points, seconds) >= 0)
        {
            return this;
        }
        var points = (double[])Points.Clone();
        points[index] = seconds;
        Array.Sort(points);
        return this with { Points = points };
    }

    public BeatMap Remove(int index)
    {
        ValidateIndex(index);
        return Points.Length == 1
            ? Empty
            : this with { Points = [.. Points.AsSpan(0, index), .. Points.AsSpan(index + 1)] };
    }

    /// <summary>首拍为零，在相邻拍点间插值。边缘按最近间隔延伸，空拍表返回零。</summary>
    public double BeatAt(double seconds)
    {
        if (!double.IsFinite(seconds))
        {
            throw new ArgumentOutOfRangeException(nameof(seconds));
        }
        if (Points.Length < 2)
        {
            return Points.Length == 0 ? 0 : (seconds - Points[0]) * Bpm / 60;
        }
        var found = Array.BinarySearch(Points, seconds);
        if (found >= 0)
        {
            return found;
        }
        var left = Math.Clamp(~found - 1, 0, Points.Length - 2);
        return left + (seconds - Points[left]) / (Points[left + 1] - Points[left]);
    }

    private void ValidateIndex(int index)
    {
        if ((uint)index >= (uint)Points.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }
    }

    private static void ValidateTime(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(seconds));
        }
    }
}
