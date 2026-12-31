using System.Globalization;

namespace NanoVideo.Core.Projects;

internal static class VideoTimeText
{
    private static readonly CultureInfo invariant = CultureInfo.InvariantCulture;

    internal static string Format(VideoTime value, VideoTimeFormat format, FrameRate? rate, int? sampleRate)
    {
        switch (format)
        {
            case VideoTimeFormat.Clock:
                return value.FormatClock();
            case VideoTimeFormat.Timecode:
            case VideoTimeFormat.DropFrame:
                ArgumentNullException.ThrowIfNull(rate);
                var drop = format == VideoTimeFormat.DropFrame;
                var nominal = Nominal(rate);
                var frames = value.ToFrames(rate);
                if (drop)
                {
                    var skipped = rate.DropFrameCount;
                    if (skipped == 0)
                    {
                        throw new ArgumentException(nameof(rate));
                    }
                    var perMinute = nominal * 60 - skipped;
                    var perTen = 10 * perMinute + skipped;
                    var magnitude = Math.Abs(frames);
                    var minutes = magnitude / perTen * 9 + (magnitude % perTen - skipped) / perMinute;
                    frames = checked(frames + Math.Sign(frames) * skipped * minutes);
                }
                return Stamp(frames, nominal, drop ? ';' : ':', Math.Max(2, (nominal - 1).ToString(invariant).Length));
            case VideoTimeFormat.Frames:
                ArgumentNullException.ThrowIfNull(rate);
                return value.ToFrames(rate).ToString(invariant);
            case VideoTimeFormat.Samples:
                return value.ToSamples(sampleRate ?? throw new ArgumentNullException(nameof(sampleRate))).ToString(invariant);
            case VideoTimeFormat.Seconds:
                return value.TotalSeconds.ToString("R", invariant);
            case VideoTimeFormat.Milliseconds:
                return value.TotalMilliseconds.ToString("R", invariant);
            case VideoTimeFormat.Microseconds:
                return value.TotalMicroseconds.ToString("R", invariant);
            default:
                throw new ArgumentOutOfRangeException(nameof(format));
        }
    }

    private static int Nominal(FrameRate rate) =>
        Math.Max(1, (int)Math.Round((double)rate.Numerator / rate.Denominator, MidpointRounding.AwayFromZero));

    internal static string Clock(VideoTime value, bool milliseconds, bool microseconds, bool compact)
    {
        var scale = microseconds ? 1000000 : 1000;
        return Stamp(value.ToSamples(scale), scale, '.', microseconds ? 6 : milliseconds ? 3 : 0, compact);
    }

    private static string Stamp(long units, int scale, char separator, int digits, bool compact = false)
    {
        var count = Math.Abs(units);
        var seconds = count / scale;
        var suffix = digits > 0 ? separator + (count % scale).ToString("D" + digits, invariant) : "";
        var sign = units < 0 ? "-" : "";
        var hours = compact && seconds < 3600 ? "" : (seconds / 3600).ToString("D2", invariant) + ":";
        return FormattableString.Invariant($"{sign}{hours}{seconds / 60 % 60:00}:{seconds % 60:00}{suffix}");
    }

    internal static bool TryParse(string? text, VideoTimeFormat format, FrameRate? rate, int? sampleRate, out VideoTime value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }
        var token = text.Trim();
        var negative = token[0] == '-';
        if (negative || token[0] == '+')
        {
            token = token[1..];
        }
        if (token.Length == 0 || token[0] is '+' or '-')
        {
            return false;
        }
        double seconds;
        if (token.Contains(':'))
        {
            if (!TryClock(token, rate, out seconds))
            {
                return false;
            }
        }
        else
        {
            var suffix = token.AsSpan().TrimEnd("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZµμ");
            var unit = token[suffix.Length..].ToLowerInvariant();
            var kind = unit switch
            {
                "s" => VideoTimeFormat.Seconds,
                "ms" => VideoTimeFormat.Milliseconds,
                "us" or "µs" or "μs" => VideoTimeFormat.Microseconds,
                "f" => VideoTimeFormat.Frames,
                "smp" => VideoTimeFormat.Samples,
                "" => format,
                _ => (VideoTimeFormat)(-1)
            };
            if (!TryNumber(suffix.TrimEnd(), out var count))
            {
                return false;
            }
            seconds = kind switch
            {
                VideoTimeFormat.Seconds or VideoTimeFormat.Clock or VideoTimeFormat.Timecode or VideoTimeFormat.DropFrame => count,
                VideoTimeFormat.Frames when rate is not null => count * rate.Denominator / rate.Numerator,
                VideoTimeFormat.Samples when sampleRate > 0 => count / sampleRate.Value,
                VideoTimeFormat.Milliseconds => count / 1000,
                VideoTimeFormat.Microseconds => count / 1000000,
                _ => double.NaN
            };
        }
        if (!double.IsFinite(seconds))
        {
            return false;
        }
        value = VideoTime.FromSeconds(negative ? -seconds : seconds);
        return true;
    }

    private static bool TryNumber(ReadOnlySpan<char> text, out double value)
    {
        const NumberStyles STYLES = NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent;
        return (double.TryParse(text, STYLES, invariant, out value) ||
            double.TryParse(text, STYLES, CultureInfo.CurrentCulture, out value)) && double.IsFinite(value);
    }

    private static bool TryClock(string text, FrameRate? rate, out double seconds)
    {
        seconds = 0;
        var parts = text.Split(':', ';');
        var drop = text.Contains(';');
        if (parts.Length is < 2 or > 4 || drop && (parts.Length != 4 || text.Count(c => c == ';') != 1 ||
            text.LastIndexOf(';') < text.LastIndexOf(':')))
        {
            return false;
        }
        var hasHours = parts.Length > 2;
        var hours = 0L;
        if (hasHours && !long.TryParse(parts[0], NumberStyles.None, invariant, out hours) ||
            !long.TryParse(parts[hasHours ? 1 : 0], NumberStyles.None, invariant, out var minutes) ||
            hasHours && minutes >= 60)
        {
            return false;
        }
        var field = parts[hasHours ? 2 : 1];
        if (parts.Length < 4)
        {
            if (!TryNumber(field, out var fraction) || fraction >= 60)
            {
                return false;
            }
            seconds = hours * 3600d + minutes * 60d + fraction;
            return true;
        }
        if (rate is null || !int.TryParse(field, NumberStyles.None, invariant, out var whole) || whole >= 60 ||
            !int.TryParse(parts[3], NumberStyles.None, invariant, out var frames) || frames >= Nominal(rate))
        {
            return false;
        }
        var skipped = drop ? rate.DropFrameCount : 0;
        if (drop && (skipped == 0 || minutes % 10 != 0 && whole == 0 && frames < skipped))
        {
            return false;
        }
        var totalMinutes = (Int128)hours * 60 + minutes;
        var index = (totalMinutes * 60 + whole) * Nominal(rate) + frames - skipped * (totalMinutes - totalMinutes / 10);
        if (index > long.MaxValue)
        {
            return false;
        }
        seconds = VideoTime.FromFrames((long)index, rate).TotalSeconds;
        return true;
    }
}
