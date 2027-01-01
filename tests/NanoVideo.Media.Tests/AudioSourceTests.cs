using System.Diagnostics;

namespace NanoVideo.Media.Tests;

public sealed class AudioSourceTests
{
    [Fact]
    public async Task DecodesStereoAndComputesSpectrumWaveformAndEnvelope()
    {
        using var input = new AudioFixture();
        using var audio = await AudioSource.LoadAsync(input.Path);
        Assert.Equal(2, audio.DurationSeconds);
        var result = audio.Analyze(0.5, 64);
        Assert.InRange(result.Energy, 0.353f, 0.354f);
        Assert.InRange(result.Spectrum.Max(), 0.499f, 0.501f);
        Assert.Equal(34, Array.IndexOf(result.Spectrum, result.Spectrum.Max()));
        Assert.Equal(64, result.Waveform.Length);
        Assert.True(result.Waveform.Max() > 0.4f && result.Waveform.Min() < -0.4f);
        Assert.All(result.Envelope, value => Assert.InRange(value, 0.49f, 0.501f));
        Assert.Equal([0.5f, 0.5f, 0, 0], audio.GetWaveform(4));
    }

    [Fact]
    public async Task ConcurrentSeekingAndFrameExportReadTheSameWindow()
    {
        using var input = new AudioFixture();
        using var audio = await AudioSource.LoadAsync(input.Path);
        var expected = audio.Analyze(0.25);
        await Parallel.ForEachAsync(Enumerable.Range(0, 40), (i, _) =>
        {
            Assert.Equal(0, audio.Analyze(1.3 + i * 0.01).Energy);
            var actual = audio.Analyze(0.25);
            Assert.Equal(expected.Spectrum, actual.Spectrum);
            Assert.Equal(expected.Waveform, actual.Waveform);
            return ValueTask.CompletedTask;
        });
        Assert.Equal(0, audio.Analyze(-0.001).Energy);
        Assert.Equal(0, audio.Analyze(audio.DurationSeconds).Energy);
    }

    [Fact]
    public async Task DecodesFlacAndRejectsCorruptInput()
    {
        using var input = new AudioFixture();
        var path = Path.ChangeExtension(input.Path, ".flac");
        using var encode = Process.Start(new ProcessStartInfo(MediaTools.Resolve("ffmpeg"))
        {
            UseShellExecute = false,
            ArgumentList = { "-nostdin", "-loglevel", "error", "-i", input.Path, path }
        })!;
        await encode.WaitForExitAsync();
        Assert.Equal(0, encode.ExitCode);
        using var audio = await AudioSource.LoadAsync(path);
        Assert.InRange(audio.Analyze(0.5).Energy, 0.353f, 0.354f);
        await File.WriteAllTextAsync(path, "invalid");
        await Assert.ThrowsAsync<InvalidDataException>(() => AudioSource.LoadAsync(path));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AudioSource.LoadAsync(path, new(true)));
    }

    [Fact]
    public async Task PlayerPausesSeeksResumesAndReachesEndWithSilentDevice()
    {
        using var input = new AudioFixture(3, silent: true);
        using var device = new ControlledAudioOutput();
        using var player = new AudioPlayer(() => device);
        player.Play(input.Path);
        await UntilAsync(device, () => player.PositionSeconds > 0.1 || !player.IsPlaying);
        Assert.Null(player.Error);
        Assert.True(player.IsPlaying);
        player.Pause();
        var paused = player.PositionSeconds;
        await Task.Delay(80);
        Assert.Equal(paused, player.PositionSeconds);
        player.Seek(1);
        Assert.False(player.IsPlaying);
        Assert.Equal(1, player.PositionSeconds);
        player.Resume();
        await UntilAsync(device, () => player.PositionSeconds > 1.1 || !player.IsPlaying);
        Assert.True(player.IsPlaying);
        player.Seek(2.5);
        await UntilAsync(device, () => !player.IsPlaying);
        Assert.Null(player.Error);
        Assert.InRange<double>(player.PositionSeconds, 2.7, 3.1);
        player.Stop();
        Assert.Equal(0, player.PositionSeconds);
    }

    private static async Task UntilAsync(ControlledAudioOutput device, Func<bool> completed)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!completed())
        {
            device.Advance(960);
            await Task.Delay(5, deadline.Token);
        }
    }
}
