namespace NanoVideo.Media.Tests;

public sealed class AudioSampleReaderTests
{
    [Fact]
    public async Task OutputGainChangesApplyToQueuedAudioWithoutRestartingTheClock()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var first = new ControlledAudioOutput();
        using var second = new ControlledAudioOutput();
        var devices = new Queue<ControlledAudioOutput>([first, second]);
        using var player = new AudioPlayer(() => devices.Dequeue());
        Assert.Equal(1, player.Volume);
        player.Volume = 0;
        player.Play((_, samples) => samples.Fill(.75f), 0, 2);
        await WaitForOutput();
        Assert.Equal(0, first.StartingGain);
        first.Advance(2400);
        Assert.Equal(.05, player.PositionSeconds, 6);
        player.Volume = .375;
        Assert.Equal(.375f, first.Gain);
        Assert.Equal(.05, player.PositionSeconds, 6);
        Assert.True(player.IsPlaying);
        player.Pause();
        player.Resume();
        await WaitForOutput();
        Assert.Equal(.375f, second.StartingGain);
        player.Volume = 0;
        Assert.Equal(0, second.Gain);
        second.Advance(2400);
        Assert.Equal(.1, player.PositionSeconds, 6);
        Assert.Null(player.Error);

        async Task WaitForOutput()
        {
            while (player.IsPlaying && player.QueueSample is null)
            {
                await Task.Delay(1, timeout.Token);
            }
            Assert.Null(player.Error);
            Assert.NotNull(player.QueueSample);
        }
    }

    [Theory]
    [InlineData(-.1)]
    [InlineData(1.1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void InvalidVolumeDoesNotReplaceTheActiveSetting(double value)
    {
        using var player = new AudioPlayer { Volume = .4 };
        Assert.Throws<ArgumentOutOfRangeException>(() => player.Volume = value);
        Assert.Equal(.4, player.Volume);
    }

    [Fact]
    public async Task PauseReturnsBeforeDeviceDrainButCompletesAtTheFinalClock()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var release = new ManualResetEventSlim();
        var pausing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var device = new ControlledAudioOutput
        {
            Pausing = () =>
            {
                pausing.TrySetResult();
                release.Wait(timeout.Token);
            }
        };
        using var player = new AudioPlayer(() => device);
        player.Play((_, samples) => samples.Clear(), 0, 2);
        while (player.PositionSeconds == 0)
        {
            device.Advance(480);
            await Task.Delay(1, timeout.Token);
        }
        var position = player.PositionSeconds;
        var stop = player.PauseAsync();
        try
        {
            await pausing.Task.WaitAsync(timeout.Token);
            Assert.False(player.IsPlaying);
            Assert.False(stop.IsCompleted);
            Assert.Same(stop, player.PauseAsync());
            device.Advance(960);
        }
        finally
        {
            release.Set();
        }
        await stop.WaitAsync(timeout.Token);
        Assert.Equal(position + .02, player.PositionSeconds, 6);
        Assert.Null(player.QueueSample);
        player.Resume();
        while (player.PositionSeconds <= position + .02)
        {
            device.Advance(480);
            await Task.Delay(1, timeout.Token);
        }
        player.Pause();
        Assert.Null(player.Error);
    }

    [Fact]
    public async Task DeviceQueueSampleExcludesStartupAndCountsEachObservedDepletionOnce()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var device = new ControlledAudioOutput();
        using var player = new AudioPlayer(() => device);
        using var resume = new ManualResetEventSlim();
        player.Play((first, output) =>
        {
            if (first >= 9600)
            {
                resume.Wait(timeout.Token);
            }
            output.Clear();
        }, 0, 2);
        try
        {
            while (player.QueueSample is null)
            {
                await Task.Delay(1, timeout.Token);
            }
            Assert.Equal((0L, 9600, 0L), player.QueueSample);
            device.Advance(9600);
            Assert.Equal(.2, player.PositionSeconds, 6);
            Assert.Equal((9600L, 0, 1L), player.QueueSample);
            Assert.Equal(.2, player.PositionSeconds, 6);
            Assert.Equal((9600L, 0, 1L), player.QueueSample);
        }
        finally
        {
            resume.Set();
            player.Stop();
        }
        Assert.Null(player.QueueSample);
    }

    [Fact]
    public async Task CustomReadersStartAtTheRequestedFrameAndStopAtTheExactDeviceBoundary()
    {
        const int FIRST = 1357;
        const int COUNT = 19223;
        using var output = new RecordingAudioOutput();
        using var player = new AudioPlayer(() => output) { Volume = 0 };
        player.Play((first, samples) =>
        {
            for (var i = 0; i < samples.Length; i += 2)
            {
                samples[i] = (first + i / 2) / 32768f;
                samples[i + 1] = -samples[i];
            }
        }, FIRST / (double)AudioMix.SAMPLE_RATE, (FIRST + COUNT) / (double)AudioMix.SAMPLE_RATE);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (player.IsPlaying)
        {
            await Task.Delay(1, timeout.Token);
        }
        Assert.Null(player.Error);
        Assert.Equal(0, output.Gain);
        Assert.Equal(2 * COUNT, output.Samples.Count);
        for (var i = 0; i < COUNT; i++)
        {
            Assert.Equal((FIRST + i) / 32768f, output.Samples[2 * i]);
            Assert.Equal(-(FIRST + i) / 32768f, output.Samples[2 * i + 1]);
        }
        Assert.Equal((FIRST + COUNT) / (double)AudioMix.SAMPLE_RATE, player.PositionSeconds.TotalSeconds);
        player.Stop();
        player.Resume();
        Assert.False(player.IsPlaying);
    }
}
