using System.Text.Json;
using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Tests;

public sealed class VideoTimeTests
{
    [Fact]
    public void FormatsNeverQuantizeTheValueAndJsonRemainsNumeric()
    {
        const double SECONDS = 350.74133333333333;
        var time = VideoTime.FromSeconds(SECONDS);
        Assert.Equal("00:05:50.741", time.Format());
        Assert.Equal("00:05:50:22", time.Format(VideoTimeFormat.Timecode, new(30)));
        Assert.Equal(16835584, time.ToSamples(48000));
        Assert.Equal(10522, time.ToFrames(new(30), TimeRounding.Floor));
        Assert.Equal(10523, time.ToFrames(new(30), TimeRounding.Ceiling));
        Assert.Equal(10522.24, time.TotalFrames(new(30)), 9);
        Assert.Equal(16835584d, time.TotalSamples(48000), 7);
        Assert.Equal(SECONDS, time.TotalSeconds);
        Assert.Equal(JsonSerializer.Serialize(SECONDS), JsonSerializer.Serialize(time));
        Assert.Equal(time, JsonSerializer.Deserialize<VideoTime>("350.74133333333333"));
        Assert.Equal(time, VideoTime.Parse(time.Format(VideoTimeFormat.Seconds)));
    }

    [Fact]
    public void ConvertedClipRangeAndKeyframeStillUseNumericSeconds()
    {
        const double DURATION = 350.74133333333333;
        var clip = JsonSerializer.Deserialize<Clip>("""
            {"Name":"Title","Start":0.25,"Duration":350.74133333333333,"SourceIn":1.5,"Speed":2,
             "LocalOffset":0.1,"FadeIn":0.5,"Curves":[{"Property":"Volume","Keys":[{"Time":0.1,"Value":1}]}]}
            """)!;
        var data = JsonSerializer.SerializeToElement(clip);
        Assert.Equal(DURATION, data.GetProperty("Duration").GetDouble());
        Assert.Equal(.1, data.GetProperty("Curves")[0].GetProperty("Keys")[0].GetProperty("Time").GetDouble());
        Assert.Equal(VideoTime.FromSeconds(3.5), clip.SourceTime(clip.Start + 1));
        Assert.Equal(DURATION, Convert.ToDouble((object)clip.Duration));
        var range = JsonSerializer.Deserialize<VideoRange>("""{"Start":0.25,"End":null}""")!;
        Assert.Null(range.End);
        Assert.Equal(clip.Duration, range.Duration(clip.End));
        Assert.Null(JsonSerializer.Deserialize<EffectInstance>("""{"Start":0.5}""")!.Duration);
        Assert.False(JsonSerializer.SerializeToElement(new FrameRate(30)).TryGetProperty("SupportsDropFrame", out _));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<VideoTime>("\"3\""));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<VideoTime>("1e500"));
    }

    [Fact]
    public void ClockPrecisionAndExplicitAlignmentKeepTheHalfOpenBoundary()
    {
        var frameRate = new FrameRate(30000, 1001);
        var time = VideoTime.FromMilliseconds(59999.6);
        Assert.Equal("01:00.000", time.FormatClock(compact: true));
        Assert.Equal("00:00:59.999600", time.FormatClock(microseconds: true));
        Assert.Equal("00:01:00", time.FormatClock(milliseconds: false));
        Assert.Equal(VideoTime.FromSeconds(.25), VideoTime.Parse("12000", VideoTimeFormat.Samples, sampleRate: 48000));
        Assert.Equal(VideoTime.FromSeconds(.25), VideoTime.Parse("250ms", VideoTimeFormat.Frames, frameRate));
        Assert.Equal(VideoTime.FromFrames(1, frameRate), VideoTime.FromFrames(.5, frameRate).SnapToFrame(frameRate));
        Assert.Equal(VideoTime.FromSamples(-2, 48000), VideoTime.FromSamples(-1.25, 48000)
            .SnapToSample(48000, TimeRounding.Floor));
        Assert.Equal(VideoTime.Zero, VideoTime.Clamp(-time, VideoTime.Zero, time));
        foreach (var index in new long[] { -991, -31, -1, 0, 1, 31, 991, 30000 })
        {
            var onGrid = VideoTime.FromFrames(index, frameRate);
            var before = VideoTime.FromSeconds(Math.BitDecrement(onGrid.TotalSeconds));
            var after = VideoTime.FromSeconds(Math.BitIncrement(onGrid.TotalSeconds));
            Assert.Equal(index - 1, before.ToFrames(frameRate, TimeRounding.Floor));
            Assert.Equal(index + 1, after.ToFrames(frameRate, TimeRounding.Ceiling));
        }
    }

    [Fact]
    public void NormalizedParametersStayIndependentOfTheTimelineRate()
    {
        var curve = new AnimationCurve("", [new(0, 0), new(.5, .25), new(1, 1)]);
        Assert.Equal(.625, curve.EvaluatePosition(.75));
        var transition = new RigTransition(Guid.NewGuid(), Guid.NewGuid(), 2, .25);
        Assert.Equal(VideoTime.FromSeconds(.25), transition.FadeDuration(6, 2));
        Assert.Equal(VideoTime.FromSeconds(.75), (transition with { NormalizedFade = true }).FadeDuration(6, 2));
    }

    [Fact]
    public void FrameAndSampleBoundariesAreIndependent()
    {
        var rate = new FrameRate(30000, 1001);
        var stamp = VideoTime.FromFrames(30000, rate);
        Assert.Equal(1001, stamp.TotalSeconds);
        Assert.Equal(48048000L, stamp.ToSamples(48000));
        foreach (var n in new long[] { -48001, -29, 0, 1, 31, 887, 1733, 29999, 60001 })
        {
            var time = VideoTime.FromFrames(n, rate);
            var sound = VideoTime.FromSamples(n, 48000);
            foreach (var rounding in Enum.GetValues<TimeRounding>())
            {
                Assert.Equal(n, time.ToFrames(rate, rounding));
                Assert.Equal(n, sound.ToSamples(48000, rounding));
            }
        }
        Assert.Equal(-2, VideoTime.FromSeconds(-.05).ToFrames(new(30), TimeRounding.Floor));
        Assert.Equal(-1, VideoTime.FromSeconds(-.05).ToFrames(new(30), TimeRounding.Ceiling));
    }

    [Theory]
    [InlineData("25:01:02.125", 90062.125)]
    [InlineData("-01:05.25", -65.25)]
    [InlineData("250ms", .25)]
    [InlineData("250us", .00025)]
    [InlineData("250µs", .00025)]
    [InlineData("48000smp", 1)]
    [InlineData("00:00:03:15", 3.5)]
    [InlineData("90f", 3)]
    [InlineData("3.125s", 3.125)]
    public void ParsesUnitsAndClockFields(string text, double seconds)
    {
        Assert.True(VideoTime.TryParse(text, VideoTimeFormat.Clock, new(30), 48000, out var time));
        Assert.Equal(seconds, time.TotalSeconds);
        Assert.Equal(seconds, VideoTime.FromTimeSpan(time.ToTimeSpan()).TotalSeconds);
        Assert.Equal(time.Format(), VideoTime.Parse(time.Format()).Format());
    }

    [Fact]
    public void DropFrameSkipsLabelsAndKeepsTheTenthMinute()
    {
        foreach (var rate in new[] { new FrameRate(30000, 1001), new FrameRate(60000, 1001) })
        {
            var multiplier = rate.Numerator / 30000;
            var first = VideoTime.FromFrames(1800 * multiplier, rate);
            Assert.Equal($"00:01:00;{2 * multiplier:00}", first.Format(VideoTimeFormat.DropFrame, rate));
            Assert.False(VideoTime.TryParse("00:01:00;00", rate, out _));
            var tenth = VideoTime.FromFrames(17982 * multiplier, rate);
            Assert.Equal("00:10:00;00", tenth.Format(VideoTimeFormat.DropFrame, rate));
            Assert.Equal(tenth, VideoTime.Parse("00:10:00;00", rate));
        }
    }

    [Theory]
    [InlineData("00:00:00:30")]
    [InlineData("00:60:00.000")]
    [InlineData("00:00:00;15")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("1e500")]
    [InlineData("1:02:03.4:05")]
    [InlineData("1smp")]
    public void RejectsInvalidOrAmbiguousValues(string value)
    {
        Assert.False(VideoTime.TryParse(value, new(30), out _));
    }
}
