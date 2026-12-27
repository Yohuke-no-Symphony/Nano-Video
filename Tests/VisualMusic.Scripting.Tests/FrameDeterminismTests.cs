using VisualMusic.Core.Frames;

namespace VisualMusic.Scripting.Tests;

public sealed class FrameDeterminismTests
{
    [Theory]
    [InlineData("return DateTime.UtcNow.Second;")]
    [InlineData("return Random.Shared.NextDouble();")]
    [InlineData("return new Random().NextDouble();")]
    public void FlagsAmbientSourcesWithoutBlockingCompilation(string source)
    {
        var result = ScriptLanguage.Analyze(source);
        Assert.True(result.Success);
        Assert.Contains(result.Diagnostics, item => item.Id == "VM2004" && item.Line == 1 && !item.IsError);
    }

    [Fact]
    public void SeededFrameSamplesSurviveReverseSeek()
    {
        var frame = new FrameContext(102, new(60));
        var value = frame.RandomValue(71, 99);
        Assert.NotEqual(value, frame.RandomValue(71, 98));
        Assert.NotEqual(value, (frame with { FrameIndex = 106 }).RandomValue(71, 99));
        Assert.Equal(value, new FrameContext(102, new(60)).RandomValue(71, 99));
        Assert.Empty(ScriptLanguage.Analyze("return frame.RandomValue(71, 99);").Diagnostics);
    }
}
