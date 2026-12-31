using System.Globalization;
using System.Text.Json.Serialization;

namespace NanoVideo.Core.Projects;

/// <summary>A signed time or duration in seconds. Frame and sample grids always belong to the caller.</summary>
[JsonConverter(typeof(VideoTimeConverter))]
public readonly record struct VideoTime : IComparable, IComparable<VideoTime>, IFormattable, IConvertible
{
    private VideoTime(double seconds)
    {
        TotalSeconds = seconds;
    }

    public static VideoTime Zero => default;
    public double TotalSeconds { get; }
    public double TotalMilliseconds => TotalSeconds * 1000;
    public double TotalMicroseconds => TotalSeconds * 1000000;
    public double TotalMinutes => TotalSeconds / 60;
    public double TotalHours => TotalSeconds / 3600;

    public static VideoTime FromSeconds(double seconds)
    {
        if (!double.IsFinite(seconds))
        {
            throw new ArgumentOutOfRangeException(nameof(seconds));
        }
        return new(seconds);
    }

    public static VideoTime FromMilliseconds(double value) => FromSeconds(value / 1000);
    public static VideoTime FromMicroseconds(double value) => FromSeconds(value / 1000000);
    public static VideoTime FromMinutes(double value) => FromSeconds(value * 60);
    public static VideoTime FromHours(double value) => FromSeconds(value * 3600);
    public static VideoTime FromTimeSpan(TimeSpan value) => new(value.TotalSeconds);
    public static VideoTime FromFrames(long frames, FrameRate frameRate) =>
        FromFrames((double)frames, frameRate);
    public static VideoTime FromFrames(double frames, FrameRate frameRate) =>
        FromSeconds(frames * frameRate.Denominator / frameRate.Numerator);

    public static VideoTime FromSamples(long samples, int sampleRate) => FromSamples((double)samples, sampleRate);
    public static VideoTime FromSamples(double samples, int sampleRate)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        return FromSeconds(samples / sampleRate);
    }

    public TimeSpan ToTimeSpan() => TimeSpan.FromTicks(Round(TotalSeconds * TimeSpan.TicksPerSecond, TimeRounding.Nearest));

    public double TotalFrames(FrameRate rate) => TotalSeconds * rate.Numerator / rate.Denominator;

    public double TotalSamples(int sampleRate)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        return TotalSeconds * sampleRate;
    }

    public long ToFrames(FrameRate frameRate, TimeRounding rounding = TimeRounding.Nearest) =>
        OnGrid(frameRate.Numerator, frameRate.Denominator, rounding);

    public long ToSamples(int sampleRate, TimeRounding rounding = TimeRounding.Nearest)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        return OnGrid(sampleRate, 1, rounding);
    }

    private long OnGrid(int numerator, int denominator, TimeRounding rounding)
    {
        var units = TotalSeconds * numerator / denominator;
        var nearest = Math.Round(units);
        // Reverse the conversion to recognize exact grid positions without moving adjacent subframes.
        var grid = nearest * denominator / numerator;
        if (grid == TotalSeconds)
        {
            return Round(nearest, rounding);
        }
        if (units == nearest)
        {
            // Multiplication can round the adjacent double to the same integer as the grid point.
            units = TotalSeconds < grid ? Math.BitDecrement(units) : Math.BitIncrement(units);
        }
        return Round(units, rounding);
    }

    private static long Round(double value, TimeRounding rounding) => checked((long)(rounding switch
    {
        TimeRounding.Nearest => Math.Round(value, MidpointRounding.AwayFromZero),
        TimeRounding.Floor => Math.Floor(value),
        TimeRounding.Ceiling => Math.Ceiling(value),
        _ => throw new ArgumentOutOfRangeException(nameof(rounding))
    }));

    public VideoTime SnapToFrame(FrameRate rate, TimeRounding rounding = TimeRounding.Nearest) =>
        FromFrames(ToFrames(rate, rounding), rate);
    public VideoTime FloorToFrame(FrameRate rate) => SnapToFrame(rate, TimeRounding.Floor);
    public VideoTime CeilingToFrame(FrameRate rate) => SnapToFrame(rate, TimeRounding.Ceiling);
    public VideoTime SnapToSample(int rate, TimeRounding rounding = TimeRounding.Nearest) =>
        FromSamples(ToSamples(rate, rounding), rate);
    public static VideoTime Clamp(VideoTime time, VideoTime min, VideoTime max) =>
        new(Math.Clamp(time.TotalSeconds, min.TotalSeconds, max.TotalSeconds));

    public string Format(VideoTimeFormat format = VideoTimeFormat.Clock, FrameRate? frameRate = null, int? sampleRate = null) =>
        VideoTimeText.Format(this, format, frameRate, sampleRate);

    public string FormatClock(bool milliseconds = true, bool microseconds = false, bool compact = false) =>
        VideoTimeText.Clock(this, milliseconds, microseconds, compact);

    public static bool TryParse(string? text, VideoTimeFormat format, FrameRate? frameRate, int? sampleRate,
        out VideoTime result) => VideoTimeText.TryParse(text, format, frameRate, sampleRate, out result);

    public static bool TryParse(string? text, FrameRate? frameRate, out VideoTime result) =>
        TryParse(text, VideoTimeFormat.Clock, frameRate, null, out result);

    public static bool TryParse(string? text, out VideoTime result) => TryParse(text, null, out result);

    public static VideoTime Parse(string text, FrameRate? frameRate = null, int? sampleRate = null) =>
        TryParse(text, VideoTimeFormat.Clock, frameRate, sampleRate, out var value) ? value : throw new FormatException(text);

    public static VideoTime Parse(string text, VideoTimeFormat format, FrameRate? frameRate = null, int? sampleRate = null) =>
        TryParse(text, format, frameRate, sampleRate, out var value) ? value : throw new FormatException(text);

    // Existing numeric bindings, diagnostics and stable keys use seconds. UI editors opt into Format explicitly.
    public override string ToString() => TotalSeconds.ToString("R", CultureInfo.CurrentCulture);
    public string ToString(IFormatProvider? formatProvider) => TotalSeconds.ToString("R", formatProvider);
    public string ToString(string? format) => ToString(format, CultureInfo.CurrentCulture);
    public string ToString(string? format, IFormatProvider? formatProvider) => TotalSeconds.ToString(format, formatProvider);
    int IComparable.CompareTo(object? obj) => obj is null ? 1 : obj is VideoTime time
        ? CompareTo(time) : throw new ArgumentException(nameof(obj));
    public int CompareTo(VideoTime other) => TotalSeconds.CompareTo(other.TotalSeconds);

    // Previously generated script wrappers return object and use Convert.ToDouble after boxing.
    TypeCode IConvertible.GetTypeCode() => TypeCode.Double;
    double IConvertible.ToDouble(IFormatProvider? provider) => TotalSeconds;
    float IConvertible.ToSingle(IFormatProvider? provider) => (float)TotalSeconds;
    decimal IConvertible.ToDecimal(IFormatProvider? provider) => Convert.ToDecimal(TotalSeconds);
    long IConvertible.ToInt64(IFormatProvider? provider) => Convert.ToInt64(TotalSeconds);
    int IConvertible.ToInt32(IFormatProvider? provider) => Convert.ToInt32(TotalSeconds);
    short IConvertible.ToInt16(IFormatProvider? provider) => Convert.ToInt16(TotalSeconds);
    ulong IConvertible.ToUInt64(IFormatProvider? provider) => Convert.ToUInt64(TotalSeconds);
    uint IConvertible.ToUInt32(IFormatProvider? provider) => Convert.ToUInt32(TotalSeconds);
    ushort IConvertible.ToUInt16(IFormatProvider? provider) => Convert.ToUInt16(TotalSeconds);
    byte IConvertible.ToByte(IFormatProvider? provider) => Convert.ToByte(TotalSeconds);
    sbyte IConvertible.ToSByte(IFormatProvider? provider) => Convert.ToSByte(TotalSeconds);
    bool IConvertible.ToBoolean(IFormatProvider? provider) => Convert.ToBoolean(TotalSeconds);
    char IConvertible.ToChar(IFormatProvider? provider) => throw new InvalidCastException();
    DateTime IConvertible.ToDateTime(IFormatProvider? provider) => throw new InvalidCastException();
    object IConvertible.ToType(Type type, IFormatProvider? provider) =>
        type == typeof(VideoTime) ? this : Convert.ChangeType(TotalSeconds, type, provider);

    // Legacy numeric callers validate their inputs at the editing boundary, including invalid drafts.
    public static implicit operator VideoTime(double seconds) => new(seconds);
    public static implicit operator double(VideoTime value) => value.TotalSeconds;
    public static VideoTime operator +(VideoTime left, VideoTime right) => new(left.TotalSeconds + right.TotalSeconds);
    public static VideoTime operator -(VideoTime left, VideoTime right) => new(left.TotalSeconds - right.TotalSeconds);
    public static VideoTime operator -(VideoTime value) => new(-value.TotalSeconds);
    public static VideoTime operator *(VideoTime time, double scale) => new(time.TotalSeconds * scale);
    public static VideoTime operator *(double scale, VideoTime time) => time * scale;
    public static VideoTime operator /(VideoTime time, double divisor) => new(time.TotalSeconds / divisor);
    public static VideoTime operator /(VideoTime time, long divisor) => time / (double)divisor;
    public static double operator /(VideoTime left, VideoTime right) => left.TotalSeconds / right.TotalSeconds;
    public static bool operator <(VideoTime left, VideoTime right) => left.TotalSeconds < right.TotalSeconds;
    public static bool operator >(VideoTime left, VideoTime right) => left.TotalSeconds > right.TotalSeconds;
    public static bool operator <=(VideoTime left, VideoTime right) => left.TotalSeconds <= right.TotalSeconds;
    public static bool operator >=(VideoTime left, VideoTime right) => left.TotalSeconds >= right.TotalSeconds;
}
