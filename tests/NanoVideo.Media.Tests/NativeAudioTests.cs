using System.Diagnostics;
using NanoVideo.Media.Interop;

namespace NanoVideo.Media.Tests;

public sealed class NativeAudioTests
{
    [Fact]
    public async Task BufferedSamplesDoNotAdvanceUntilConsumed()
    {
        using var input = new AudioFixture(.5, silent: true);
        using var device = new ControlledAudioOutput();
        using var player = new AudioPlayer(() => device);
        player.Play(input.Path);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (device.Queued < 9600 && player.IsPlaying)
        {
            await Task.Delay(5, timeout.Token);
        }
        await Task.Delay(100, timeout.Token);
        Assert.Null(player.Error);
        Assert.True(player.IsPlaying);
        Assert.Equal(0, player.PositionSeconds);
        device.Advance(4800);
        while (player.PositionSeconds == 0 && player.IsPlaying)
        {
            await Task.Delay(5, timeout.Token);
        }
        Assert.Equal(.1, player.PositionSeconds, 6);
        player.Stop();
        Assert.Equal(0, device.Queued);
    }

    [Fact]
    public async Task DeviceClockAdvancesWhileTheNextSampleBlockIsBeingProduced()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var device = new ControlledAudioOutput();
        using var player = new AudioPlayer(() => device);
        using var resume = new ManualResetEventSlim();
        var filling = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        player.Play((start, output) =>
        {
            if (start >= 9600)
            {
                filling.TrySetResult();
                resume.Wait(timeout.Token);
            }
            output.Clear();
        }, 0, 2);
        try
        {
            while (!filling.Task.IsCompleted)
            {
                device.Advance(1200);
                await Task.Delay(2, timeout.Token);
            }
            var initial = player.PositionSeconds;
            device.Advance(2400);
            Assert.Equal(initial + .05, player.PositionSeconds, 6);
            device.Disconnect();
            Assert.Equal(initial + .05, player.PositionSeconds, 6);
        }
        finally
        {
            resume.Set();
            player.Stop();
        }
    }

    [Fact]
    public async Task ResampledFileSeekUsesTheFirstAudioFrameAsOrigin()
    {
        using var input = new AudioFixture();
        var path = Path.Combine(input.DirectoryPath, "延时.mka");
        using var encode = Process.Start(new ProcessStartInfo(MediaTools.Resolve("ffmpeg"))
        {
            UseShellExecute = false,
            ArgumentList =
            {
                "-nostdin", "-loglevel", "error", "-itsoffset", "1.5", "-i", input.Path, "-ar", "44100",
                "-c:a", "flac", path
            }
        })!;
        await encode.WaitForExitAsync();
        Assert.Equal(0, encode.ExitCode);
        using var mono = await AudioSource.LoadAsync(path);
        Assert.Equal(2, mono.DurationSeconds, 4);
        Assert.InRange(mono.Analyze(.25).Energy, .35f, .36f);
        var spectrum = await DualWindowSpectrum.LoadAsync(path, new(60));
        Assert.Equal(120, spectrum.FrameCount);
        Assert.All(spectrum.SpectrumAt(1.5), value => Assert.Equal(0, value));
        using var decoder = new NativeAudioDecoder(path, stereo: true);
        decoder.Open(48000, 60000);
        var samples = new float[4096];
        var count = decoder.Read(samples);
        Assert.True(count > 0);
        Assert.Equal(0, samples.Take(count).Max(Math.Abs));
    }

    [Fact]
    public async Task DisconnectStopsPlaybackAndDoesNotInventElapsedTime()
    {
        using var input = new AudioFixture(silent: true);
        using var device = new ControlledAudioOutput();
        using var player = new AudioPlayer(() => device);
        player.Play(input.Path, .5);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (device.Queued == 0 && player.IsPlaying)
        {
            await Task.Delay(5, timeout.Token);
        }
        device.Disconnect();
        while (player.IsPlaying)
        {
            await Task.Delay(5, timeout.Token);
        }
        Assert.Equal("音频设备已断开", player.Error);
        Assert.Equal(.5, player.PositionSeconds.TotalSeconds);
        Assert.Equal(0, device.Queued);
        player.Stop();
        Assert.Equal(0, player.PositionSeconds);
    }

    [AudioDeviceFact]
    public async Task RealPlayerResumesAndSeeksWithFreshQueues()
    {
        using var input = new AudioFixture(2, silent: true);
        using var player = new AudioPlayer();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        player.Play(input.Path, .1);
        while (player.IsPlaying && player.PositionSeconds < .2)
        {
            await Task.Delay(5, timeout.Token);
        }
        Assert.Null(player.Error);
        player.Pause();
        var paused = player.PositionSeconds;
        Assert.InRange<double>(paused, .2, 1.9);
        await Task.Delay(40, timeout.Token);
        Assert.Equal(paused, player.PositionSeconds);
        player.Seek(1.5);
        player.Resume();
        var previous = 1.5;
        while (player.IsPlaying)
        {
            var current = player.PositionSeconds;
            Assert.InRange<double>(current, previous, 2);
            previous = current;
            await Task.Delay(5, timeout.Token);
        }
        Assert.Null(player.Error);
        Assert.Equal(2, player.PositionSeconds, 5);
        player.Stop();
        Assert.Equal(0, player.PositionSeconds);
    }

    [AudioDeviceFact]
    public async Task RealDeviceClockDrainsSilenceAndPauses()
    {
        using var device = new NativeAudioOutput();
        Assert.Equal(1, device.Gain);
        device.Gain = 0;
        Assert.Equal(0, device.Gain);
        device.Write(new float[24000]);
        Assert.Equal((0L, 12000), device.ReadClock());
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        device.Pause(false);
        while (device.ReadClock().Played < 960)
        {
            await Task.Delay(5, timeout.Token);
        }
        device.Gain = .375f;
        Assert.Equal(.375f, device.Gain, 5);
        device.Pause(true);
        var paused = device.ReadClock();
        Assert.InRange(paused.Played, 960, 11999);
        await Task.Delay(50, timeout.Token);
        Assert.Equal(paused, device.ReadClock());
        Assert.Equal(.375f, device.Gain, 5);
        device.Pause(false);
        while (device.ReadClock().Queued != 0)
        {
            await Task.Delay(5, timeout.Token);
        }
        Assert.Equal(12000, device.ReadClock().Played);
    }
}
