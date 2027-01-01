namespace NanoVideo.Media.Tests;

public sealed class SourcePlaybackTests
{
    [Theory]
    [InlineData(.02, .07, .27)]
    [InlineData(.02, -.01, .07)]
    [InlineData(.25, .02, .4)]
    [InlineData(.00, .25, .03)]
    [InlineData(.00, .00, .03)]
    public async Task BoundedStreamingUsesSourceOffsetAndPadsOnlyMissingSamples(double start, double offset, double end)
    {
        using var input = new AudioFixture(.125);
        using var output = new RecordingAudioOutput();
        using var player = new AudioPlayer(() => output);
        player.Play(input.Path, start, end, offset);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (player.IsPlaying)
        {
            await Task.Delay(1, timeout.Token);
        }
        Assert.Null(player.Error);
        Assert.Equal(end, player.PositionSeconds.TotalSeconds);
        const int RATE = AudioMix.SAMPLE_RATE;
        var frames = (int)Math.Round((end - start) * RATE);
        Assert.Equal(frames * 2, output.Samples.Count);
        var sourceStart = (int)Math.Round((start - offset) * RATE);
        for (var index = 0; index < frames; index++)
        {
            var frame = sourceStart + index;
            var expected = frame is >= 0 and < RATE / 16
                ? (short)(16384 * Math.Sin(Math.Tau * 937.5 * frame / RATE)) / 32768f
                : 0;
            Assert.Equal(expected, output.Samples[index * 2], 5);
            Assert.Equal(expected, output.Samples[index * 2 + 1], 5);
        }
    }

    [AudioDeviceFact]
    public async Task RealOutputStopsAtTheSelectedEndEvenIfAudioIsShorter()
    {
        using var input = new AudioFixture(.125, silent: true);
        using var player = new AudioPlayer();
        player.Play(input.Path, .04, .35, .1);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (player.IsPlaying)
        {
            await Task.Delay(5, timeout.Token);
        }
        Assert.Null(player.Error);
        Assert.Equal(.35, player.PositionSeconds.TotalSeconds);
    }
}
