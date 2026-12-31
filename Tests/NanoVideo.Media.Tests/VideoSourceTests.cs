using System.Diagnostics;

namespace NanoVideo.Media.Tests;

public sealed class VideoSourceTests
{
    private static async Task<string> CreateSixtyFpsVideoAsync(AudioFixture input)
    {
        var path = Path.Combine(input.DirectoryPath, "sixty.mp4");
        using var encode = Process.Start(new ProcessStartInfo(MediaTools.Resolve("ffmpeg"))
        {
            UseShellExecute = false,
            ArgumentList =
            {
                "-nostdin", "-loglevel", "error", "-f", "lavfi", "-i", "testsrc=size=48x24:rate=60:duration=4",
                "-c:v", "libx264", "-pix_fmt", "yuv420p", "-g", "30", "-bf", "3", path
            }
        })!;
        await encode.WaitForExitAsync();
        Assert.Equal(0, encode.ExitCode);
        return path;
    }

    [Fact]
    public async Task RandomWindowsKeepOnlyRequestedPixelsUntilSequentialPrefetch()
    {
        using var input = new AudioFixture();
        var path = await CreateSixtyFpsVideoAsync(input);
        using var source = await VideoSource.OpenAsync(path, cacheBytes: 0);
        var frameBytes = source.Width * source.Height * 4L;
        var window = await source.GetFrameWindowAsync(2.002);
        Assert.Equal(2, window.Frame.Seconds);
        Assert.Equal(121 / 60d, window.EndSeconds, 10);
        Assert.Equal(frameBytes, source.CachedBytes);
        Assert.Equal(1, source.ConvertedFrames);
        Assert.Same(window.Frame, await source.GetFrameAsync(2.01));
        Assert.Equal(frameBytes, source.CachedBytes);

        await source.PrefetchAsync(2, true, default);
        Assert.Equal(2 * frameBytes, source.CachedBytes);
        var neighbor = await source.GetFrameWindowAsync(window.EndSeconds);
        Assert.Equal(window.EndSeconds, neighbor.Frame.Seconds);
        Assert.Equal(122 / 60d, neighbor.EndSeconds, 10);
        Assert.Same(window.Frame, await source.GetFrameAsync(2.01));
        Assert.Equal(2, source.ConvertedFrames);
    }

    [Fact]
    public async Task CatchingUpRecyclesBothSidesOfThePreviousPresentationWindow()
    {
        using var input = new AudioFixture();
        var path = await CreateSixtyFpsVideoAsync(input);
        using var source = await VideoSource.OpenAsync(path, cacheBytes: 0);
        var buffers = new HashSet<byte[]>(ReferenceEqualityComparer.Instance);
        // After each jump the two cached frames and the decoder need three buffers in total.
        for (var i = 0; i < 120; i += 4)
        {
            var (current, end) = await source.AcquireWindowAsync(i / 60d, default);
            try
            {
                Assert.Equal(i / 60d, current.Seconds, 10);
                Assert.Equal((i + 1) / 60d, end, 10);
                buffers.Add(current.Frame.Bgra);
            }
            finally
            {
                current.Release();
            }
        }
        Assert.InRange(buffers.Count, 1, 3);
    }

    [Fact]
    public async Task FractionalPresentationTimesSelectTheExactFrameAtSixtyFps()
    {
        using var input = new AudioFixture();
        var path = await CreateSixtyFpsVideoAsync(input);
        using var source = await VideoSource.OpenAsync(path, cacheBytes: 48 * 24 * 4 * 3);
        Assert.Equal(60, source.Info.FrameRate);
        var first = await source.AcquireFrameAsync(0, default);
        var original = first.Frame.Bgra.ToArray();
        var published = await source.GetFrameAsync(1 / 60d);
        var snapshot = published.Bgra.ToArray();
        var buffers = new HashSet<byte[]>();
        for (var i = 2; i < 60; i++)
        {
            await source.PrefetchAsync(i / 60d, true, default);
            var frame = await source.AcquireFrameAsync(i / 60d, default);
            Assert.NotSame(first.Frame.Bgra, frame.Frame.Bgra);
            Assert.NotSame(published.Bgra, frame.Frame.Bgra);
            buffers.Add(frame.Frame.Bgra);
            frame.Release();
        }
        Assert.InRange(buffers.Count, 3, 4);
        Assert.Equal(snapshot, published.Bgra);
        Assert.Equal(original, first.Frame.Bgra);
        first.Release();
        foreach (var index in new[] { 0, 1, 2, 3, 4, 201, 239, 90, 91, 42, 5 })
        {
            var seconds = index / 60d;
            Assert.Equal(seconds, (await source.GetFrameAsync(seconds)).Seconds, 10);
            var afterInsert = (3960 + index) / 60d - 66;
            Assert.Equal(seconds, (await source.GetFrameAsync(afterInsert)).Seconds, 10);
            if (index > 0)
            {
                Assert.Equal((index - 1) / 60d, (await source.GetFrameAsync(seconds - 1e-7)).Seconds, 10);
            }
        }
    }

    [Fact]
    public async Task ReadsPresentationTimesAtCutsAndOnReverseSeeks()
    {
        using var directory = new AudioFixture();
        var path = Path.Combine(directory.DirectoryPath, "变帧率.mkv");
        using var encode = Process.Start(new ProcessStartInfo(MediaTools.Resolve("ffmpeg"))
        {
            UseShellExecute = false,
            ArgumentList =
            {
                "-nostdin", "-loglevel", "error", "-f", "lavfi", "-i", "testsrc=size=32x16:rate=10:duration=4",
                "-vf", "setpts=if(lt(N\\,4)\\,N\\,N+5)", "-fps_mode", "passthrough", "-c:v", "ffv1", "-g", "5", path
            }
        })!;
        await encode.WaitForExitAsync();
        Assert.Equal(0, encode.ExitCode);
        using var source = await VideoSource.OpenAsync(path, cacheBytes: 4096);
        Assert.False(source.HasAudio);
        Assert.Equal(4.5, source.DurationSeconds, 3);
        var first = await source.GetFrameAsync(.33);
        Assert.Equal(32, first.Width);
        Assert.Equal(16, first.Height);
        Assert.Equal(32 * 16 * 4, first.Bgra.Length);
        Assert.Equal(.3, first.Seconds, 6);
        var window = await source.GetFrameWindowAsync(.33);
        Assert.Equal(first, window.Frame);
        Assert.Equal(.9, window.EndSeconds, 6);
        Assert.True(window.Contains(.3));
        Assert.True(window.Contains(.899));
        Assert.False(window.Contains(.9));
        Assert.False(window.Contains(.2999));
        Assert.Equal(source.DurationSeconds, (await source.GetFrameWindowAsync(4.49)).EndSeconds);
        Assert.Equal(first.Bgra, (await source.GetFrameAsync(.89)).Bgra);
        Assert.Equal(.9, (await source.GetFrameAsync(.9)).Seconds, 6);
        Assert.Equal(4.4, (await source.GetFrameAsync(4.49)).Seconds, 6);
        Assert.Equal(first.Bgra, (await source.GetFrameAsync(.8)).Bgra);
        Assert.True(source.CachedBytes <= 4096);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.GetFrameAsync(1, new(true)));
        Assert.Equal(0, (await source.GetFrameAsync(0)).Seconds);
        source.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => source.GetFrameAsync(0));
    }

    [Fact]
    public async Task ProbeRejectsAudioOnlyForVideoWithoutRejectingTheAudioAsset()
    {
        using var input = new AudioFixture(.5);
        var info = await MediaProbe.ReadAsync(input.Path);
        Assert.True(info.HasAudio);
        Assert.Equal(48000, info.SampleRate);
        Assert.Equal(2, info.Channels);
        Assert.Equal(0, info.FrameRate);
        Assert.False(info.HasVideo);
        Assert.Equal(.5, info.DurationSeconds, 5);
        await Assert.ThrowsAsync<InvalidDataException>(() => VideoSource.OpenAsync(input.Path));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => MediaProbe.ReadAsync(input.Path, new(true)));
    }
}
