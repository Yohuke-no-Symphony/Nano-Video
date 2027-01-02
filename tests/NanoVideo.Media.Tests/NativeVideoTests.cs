using System.Diagnostics;
using System.Runtime.InteropServices;
using NanoVideo.Core.Projects;
using NanoVideo.Media.Interop;

namespace NanoVideo.Media.Tests;

public sealed class NativeVideoTests
{
    [DllImport("/System/Library/Frameworks/Metal.framework/Metal")]
    private static extern nint MTLCreateSystemDefaultDevice();

    [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    private static extern void CFRelease(nint value);

    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDevice(nint adapter, int driver, nint software, uint flags, nint levels,
        uint count, uint version, out nint device, nint level, nint context);

    private static nint CreateDevice()
    {
        if (OperatingSystem.IsMacOS())
        {
            return MTLCreateSystemDefaultDevice();
        }
        const uint BGRA_AND_VIDEO = 0x20 | 0x800;
        Marshal.ThrowExceptionForHR(D3D11CreateDevice(0, 1, 0, BGRA_AND_VIDEO, 0, 0, 7, out var device, 0, 0));
        return device;
    }

    private static async Task<VideoFrameWindow> WindowAsync(VideoSource source, double seconds,
        VideoFrameNeighborhood neighbors, VideoReadTiming? timing = null)
    {
        var (current, end) = await source.AcquireWindowAsync(seconds, default, neighbors: neighbors, timing: timing);
        return new(current.Publish(), end);
    }

    [Fact]
    public async Task EqualTimestampsUseLastImageForPlaybackSeekAndPrefetchedWindows()
    {
        using var input = new AudioFixture();
        var path = Path.Combine(input.DirectoryPath, "equal-pts.mkv");
        await EncodeAsync("-f", "lavfi", "-i", "testsrc2=size=96x64:rate=10:duration=1",
            "-vf", "setpts=floor(N/2)", "-fps_mode", "passthrough", "-c:v", "ffv1", "-g", "10", path);
        using var source = await VideoSource.OpenAsync(path, mode: HardwareMode.Cpu);
        using var raw = new NativeVideoDecoder(path, (int)HardwareMode.Cpu);
        raw.Open(source.Info.VideoStreamIndex, 0);
        var pixels = new byte[source.Width * source.Height * 4];
        var pairs = new List<VideoFrame>();
        while (raw.Read(pixels, source.Width, source.Height, null) is { } time)
        {
            pairs.Add(new(source.Width, source.Height, time, pixels.ToArray()));
        }
        Assert.Equal(10, pairs.Count);
        for (var i = 0; i < pairs.Count; i += 2)
        {
            Assert.Equal(pairs[i].Seconds, pairs[i + 1].Seconds);
            Assert.NotEqual(pairs[i].Bgra, pairs[i + 1].Bgra);
        }
        using var forward = new NativeVideoDecoder(path, (int)HardwareMode.Cpu);
        forward.Open(source.Info.VideoStreamIndex, 0);
        Assert.Equal(.1, forward.ReadForward(pixels, source.Width, source.Height, .1, out var skipped));
        Assert.True(skipped);
        Assert.Equal(pairs[3].Bgra, pixels);
        Assert.Equal(.2, forward.ReadForward(pixels, source.Width, source.Height, .15, out skipped));
        Assert.False(skipped);
        Assert.Equal(pairs[5].Bgra, pixels);
        Assert.Equal(pairs[1].Bgra, (await source.GetFrameAsync(0)).Bgra);
        var window = await source.GetFrameWindowAsync(0);
        Assert.Equal(.1, window.EndSeconds.TotalSeconds);
        Assert.Equal(pairs[3].Bgra, (await source.GetFrameAsync(.1)).Bgra);
        Assert.Equal(pairs[7].Bgra, (await source.GetFrameAsync(.3)).Bgra);
        Assert.Equal(pairs[3].Bgra, (await source.GetFrameAsync(.1)).Bgra);

        using var neighbors = new VideoFrameNeighborhood(1024 * 1024);
        using var scrub = await VideoSource.OpenAsync(path, cacheBytes: 0, mode: HardwareMode.Cpu);
        await WindowAsync(scrub, 0, neighbors);
        var high = await WindowAsync(scrub, .3, neighbors);
        Assert.Equal(pairs[7].Bgra, high.Frame.Bgra);
        var reverse = await WindowAsync(scrub, .15, neighbors);
        Assert.Equal(1, neighbors.Hits);
        Assert.Equal(.2, reverse.EndSeconds.TotalSeconds);
        Assert.Equal(pairs[3].Bgra, reverse.Frame.Bgra);
        Assert.Same(high.Frame, await scrub.GetFrameAsync(.3));
        Assert.Equal(pairs[9].Bgra, (await scrub.GetFrameAsync(.4)).Bgra);
    }

    [Fact]
    public async Task ReverseWindowsRespectSourceIdentityByteBudgetAndDecoderLifetime()
    {
        using var input = new AudioFixture();
        var path = Path.Combine(input.DirectoryPath, "window-cache.mkv");
        await EncodeAsync("-f", "lavfi", "-i", "testsrc2=size=96x64:rate=30:duration=2",
            "-c:v", "ffv1", "-g", "30", path);
        const int BUDGET = 128 * 1024;
        using var neighbors = new VideoFrameNeighborhood(BUDGET);
        using var first = await VideoSource.OpenAsync(path, cacheBytes: 0, mode: HardwareMode.Cpu);
        using var second = await VideoSource.OpenAsync(path, cacheBytes: 0, mode: HardwareMode.Cpu);
        await WindowAsync(first, 0, neighbors);
        var forward = new VideoReadTiming(.8, true);
        await WindowAsync(first, .8, neighbors, forward);
        Assert.Equal("forward", forward.Path);
        Assert.Equal(0, forward.Seeks);
        Assert.True(forward.NativeMs > 0);
        var repeat = new VideoReadTiming(.8, false);
        await WindowAsync(first, .8, neighbors, repeat);
        Assert.Equal("window", repeat.Path);
        Assert.Equal(0, repeat.NativeMs);
        Assert.InRange(neighbors.Bytes, 1, BUDGET);
        var expected = await WindowAsync(second, .78, neighbors);
        Assert.Equal(0, neighbors.Hits);
        Assert.InRange(neighbors.Bytes, 1, BUDGET);
        second.Dispose();
        Assert.Equal(0, (await first.GetFrameAsync(0)).Seconds);
        var latest = await WindowAsync(first, .8, neighbors);
        var before = first.RandomSeeks;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            first.AcquireWindowAsync(.78, default, new(true), neighbors));
        var reverse = new VideoReadTiming(.78, true);
        var actual = await WindowAsync(first, .78, neighbors, reverse);
        Assert.Equal("neighbor", reverse.Path);
        Assert.Equal(0, reverse.Seeks);
        Assert.Equal(1, neighbors.Hits);
        Assert.Equal(before, first.RandomSeeks);
        Assert.Equal(expected.Frame.Bgra, actual.Frame.Bgra);
        Assert.Equal(expected.Frame.Seconds, actual.Frame.Seconds);
        Assert.Equal(expected.EndSeconds, actual.EndSeconds);
        Assert.Same(latest.Frame, await first.GetFrameAsync(.8));
        first.Dispose();
        Assert.Equal(0, neighbors.Bytes);

        using var tiny = new VideoFrameNeighborhood(1);
        using var third = await VideoSource.OpenAsync(path, cacheBytes: 0, mode: HardwareMode.Cpu);
        await WindowAsync(third, .8, tiny);
        var seek = new VideoReadTiming(.78, true);
        Assert.Equal(expected.Frame.Bgra, (await WindowAsync(third, .78, tiny, seek)).Frame.Bgra);
        Assert.Equal("seek", seek.Path);
        Assert.Equal(1, seek.Seeks);
        if (seek.SeekMs.HasValue)
        {
            Assert.True(seek.SeekMs > 0);
            Assert.True(seek.CodecMs > 0);
            Assert.True(seek.ConversionMs > 0);
        }
        Assert.Equal(0, tiny.StoredFrames);
        Assert.Equal(0, tiny.Bytes);
    }

    [Fact]
    public async Task ForwardSelectionMatchesSequentialPixelsAndDoesNotFillSkippedIntervals()
    {
        using var input = new AudioFixture();
        var path = Path.Combine(input.DirectoryPath, "forward.mkv");
        await EncodeAsync("-f", "lavfi", "-i", "testsrc2=size=96x64:rate=10:duration=4",
            "-vf", @"setpts=if(lt(N\,10)\,N\,N+7)", "-fps_mode", "passthrough", "-c:v", "ffv1", "-g", "20", path);
        using var source = await VideoSource.OpenAsync(path, mode: HardwareMode.Cpu);
        using var sequential = new NativeVideoDecoder(path, (int)HardwareMode.Cpu);
        using var forward = new NativeVideoDecoder(path, (int)HardwareMode.Cpu);
        sequential.Open(source.Info.VideoStreamIndex, 0);
        forward.Open(source.Info.VideoStreamIndex, 0);
        var expected = new List<VideoFrame>();
        var width = source.Width;
        var height = source.Height;
        var pixels = new byte[width * height * 4];
        while (sequential.Read(pixels, width, height, null) is { } time)
        {
            expected.Add(new(width, height, time, pixels.ToArray()));
        }
        Assert.Equal(40, expected.Count);
        using var neighbors = new VideoFrameNeighborhood(1024 * 1024);
        using var scrub = await VideoSource.OpenAsync(path, cacheBytes: 0, mode: HardwareMode.Cpu);
        await WindowAsync(scrub, 0, neighbors);
        var following = await WindowAsync(scrub, 1.7, neighbors);
        var gapFrame = await WindowAsync(scrub, 1.6999, neighbors);
        Assert.Equal(1, neighbors.Hits);
        Assert.Equal(expected[9].Bgra, gapFrame.Frame.Bgra);
        Assert.Equal(following.Frame.Seconds, gapFrame.EndSeconds);
        Assert.Same(following.Frame, await scrub.GetFrameAsync(1.7));
        (double At, int Index, bool Gap)[] targets =
        [
            (0, 0, false), (.1, 1, false), (Math.BitDecrement(.7), 6, true), (.75, 7, false), (1.25, 9, true),
            (1.5, 10, false), (2.7, 20, true), (2.8, 21, false), (4.69, 39, true)
        ];
        foreach (var (at, index, gap) in targets)
        {
            var pts = forward.ReadForward(pixels, width, height, at, out var skipped);
            Assert.Equal(expected[index].Seconds, pts);
            Assert.Equal(gap, skipped);
            Assert.Equal(expected[index].Bgra, pixels);
        }
        Assert.Null(forward.ReadForward(pixels, width, height, 4.69, out _));
        var beforeCut = Math.BitDecrement(.7) - VideoSource.PTS_ROUNDING_SECONDS;
        foreach (var at in new[] { 0d, beforeCut, .7, .2, .8, 1.4, 1.69, 1.7, 3.5, 2.4, 4.3, 4.69 })
        {
            var index = expected.FindLastIndex(frame => frame.Seconds <= at);
            var window = await source.GetFrameWindowAsync(at);
            Assert.Equal(expected[index].Seconds, window.Frame.Seconds);
            Assert.Equal(expected[index].Bgra, window.Frame.Bgra);
            Assert.Equal(index + 1 < expected.Count ? expected[index + 1].Seconds : source.DurationSeconds, window.EndSeconds);
            Assert.True(window.Contains(at));
        }
        Assert.Equal(3.5, await source.StepAsync(3.6, -1), 8);
    }

    [Theory]
    [InlineData("yuv420p")]
    [InlineData("yuv420p10le")]
    public async Task ParallelColorConversionMatchesEveryPixelOfSingleThreadTiles(string format)
    {
        using var input = new AudioFixture();
        var source = $"testsrc=size=64x48:rate=25:duration=0.04,format={format},pad=96:80:16:16:color=gray";
        // Use one thread for a single tile. Gray edges isolate chroma samples and Bayer-aligned tiles should produce identical BGRA values.
        async Task<VideoFrame> Decode(string name, string filters)
        {
            var path = Path.Combine(input.DirectoryPath, name + ".mkv");
            await EncodeAsync("-f", "lavfi", "-i", source + filters, "-frames:v", "1", "-colorspace", "bt709",
                "-color_primaries", "bt709", "-color_trc", "bt709", "-color_range", "tv", "-c:v", "ffv1", path);
            using var reader = await VideoSource.OpenAsync(path, mode: HardwareMode.Cpu);
            return await reader.GetFrameAsync(0);
        }
        var tile = await Decode("tile", "");
        var large = await Decode("tiles", ",loop=loop=279:size=1:start=0,tile=20x14:nb_frames=280");
        Assert.Equal(20 * tile.Width, large.Width);
        Assert.Equal(14 * tile.Height, large.Height);
        var stride = tile.Width * 4;
        for (var y = 0; y < large.Height; y++)
        {
            var expected = tile.Bgra.AsSpan(y % tile.Height * stride, stride);
            for (var x = 0; x < large.Width; x += tile.Width)
            {
                var actual = large.Bgra.AsSpan((y * large.Width + x) * 4, stride);
                Assert.True(actual.SequenceEqual(expected), $"BGRA mismatch at tile x={x}, row={y}");
            }
        }
    }

    [Fact]
    public async Task UnsupportedHardwareFallsBackBeforeDeliveryAndPreservesStraightAlpha()
    {
        using var input = new AudioFixture();
        var path = Path.Combine(input.DirectoryPath, "透明片段.mkv");
        await EncodeAsync("-f", "lavfi", "-i", "color=red@0.5:size=64x32:duration=1,format=bgra",
            "-c:v", "ffv1", path);
        using var automatic = await VideoSource.OpenAsync(path);
        var first = await automatic.GetFrameAsync(0);
        Assert.Equal("CPU", automatic.Backend);
        Assert.False(string.IsNullOrWhiteSpace(automatic.FallbackReason));
        Assert.InRange(first.Bgra[2], (byte)250, byte.MaxValue);
        Assert.InRange(first.Bgra[3], (byte)126, (byte)129);
        using var cpu = await VideoSource.OpenAsync(path, mode: HardwareMode.Cpu);
        Assert.Equal(first.Bgra, (await cpu.GetFrameAsync(0)).Bgra);
        Assert.Equal("CPU", cpu.Backend);
        Assert.Null(cpu.FallbackReason);
        using var gpu = await VideoSource.OpenAsync(path, mode: HardwareMode.Gpu);
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => gpu.GetFrameAsync(0));
        Assert.Contains(Path.GetFileName(path), error.Message);
        Assert.Contains(OperatingSystem.IsMacOS() ? "VideoToolbox" : "D3D11VA", error.Message);
        Assert.Null(gpu.Backend);
    }

    [Fact]
    public async Task RotationAndNonZeroOriginAreAppliedOnceAcrossSeeks()
    {
        using var input = new AudioFixture();
        var plain = Path.Combine(input.DirectoryPath, "source.mp4");
        var rotated = Path.Combine(input.DirectoryPath, "旋转.mp4");
        await EncodeAsync("-f", "lavfi", "-i", "color=red:size=96x64:rate=10:duration=4",
            "-vf", "drawbox=x=48:y=0:w=48:h=64:color=blue:t=fill", "-c:v", "libx264", "-g", "10", plain);
        await EncodeAsync("-itsoffset", "2", "-display_rotation:v:0", "90", "-i", plain, "-c", "copy", rotated);
        using var source = await VideoSource.OpenAsync(rotated, cacheBytes: 1, mode: HardwareMode.Cpu);
        Assert.Equal(64, source.Width);
        Assert.Equal(96, source.Height);
        foreach (var index in new[] { 0, 37, 12, 25, 1, 39, 0 })
        {
            var frame = await source.GetFrameAsync(index / 10d);
            Assert.Equal(index / 10d, frame.Seconds, 8);
            Assert.True(frame.Bgra[0] > 220);
            Assert.True(frame.Bgra[^2] > 220);
        }
        Assert.InRange(source.CachedBytes, 1, 2 * 64 * 96 * 4);
    }

    [Theory]
    [InlineData(HardwareMode.Cpu)]
    [InlineData(HardwareMode.Auto)]
    public async Task ReturningToASelectedIntervalReusesNativePlanesWithoutMovingTheDecoder(HardwareMode mode)
    {
        using var input = new AudioFixture();
        var path = Path.Combine(input.DirectoryPath, "repeat.mp4");
        await EncodeAsync("-f", "lavfi", "-i", "testsrc2=size=640x360:rate=30:duration=2",
            "-c:v", "libx264", "-g", "30", "-pix_fmt", "yuv420p", path);
        const int BUDGET = 32 * 1024 * 1024;
        using var neighbors = new VideoFrameNeighborhood(BUDGET);
        using var video = await VideoSource.OpenAsync(path, cacheBytes: 0, mode: mode);
        using var reference = await VideoSource.OpenAsync(path, cacheBytes: 0, mode: mode);
        var first = await WindowAsync(video, .4, neighbors);
        await WindowAsync(video, 1, neighbors);
        await WindowAsync(video, 1.3, neighbors);
        var seeks = video.RandomSeeks;
        var hits = neighbors.Hits;
        foreach (var time in new[] { .41, .4, .43 })
        {
            var actual = await WindowAsync(video, time, neighbors);
            Assert.Equal(first.Frame.Seconds, actual.Frame.Seconds);
            Assert.Equal(first.EndSeconds, actual.EndSeconds);
            Assert.Equal(first.Frame.Bgra, actual.Frame.Bgra);
        }
        Assert.Equal(seeks, video.RandomSeeks);
        Assert.Equal(hits + 3, neighbors.Hits);
        Assert.InRange(neighbors.Bytes, 1, BUDGET);
        var next = await WindowAsync(video, 1.34, neighbors);
        Assert.Equal((await reference.GetFrameAsync(1.34)).Bgra, next.Frame.Bgra);
    }

    [Fact]
    public async Task TextureRequestsPreserveSoftwareFramesAndPublishedSnapshots()
    {
        using var input = new AudioFixture();
        var path = Path.Combine(input.DirectoryPath, "software.mkv");
        await EncodeAsync("-f", "lavfi", "-i", "testsrc2=size=96x64:rate=10:duration=1",
            "-c:v", "ffv1", path);
        using var video = await VideoSource.OpenAsync(path, cacheBytes: 0, mode: HardwareMode.Cpu);
        var snapshot = await video.GetFrameAsync(.24);
        var pixels = snapshot.Bgra.ToArray();
        var lease = await video.AcquireGpuFrameAsync(.24, 0, default);
        try
        {
            Assert.Equal(0, lease.Texture);
            Assert.Same(snapshot, lease.Frame);
            await video.GetFrameAsync(.81);
            Assert.Equal(pixels, lease.Frame.Bgra);
        }
        finally
        {
            lease.Release();
        }
        Assert.Equal(pixels, snapshot.Bgra);
    }

    [Fact]
    public async Task DeviceTextureHasAnIndependentPresentationWindowAndOutlivesTheDecoder()
    {
        if (Environment.GetEnvironmentVariable(OperatingSystem.IsMacOS()
            ? "NANOVIDEO_TEST_VIDEOTOOLBOX" : "NANOVIDEO_TEST_D3D11VA") != "1")
        {
            return;
        }
        using var input = new AudioFixture();
        var path = Path.Combine(input.DirectoryPath, "texture.mp4");
        await EncodeAsync("-f", "lavfi", "-i", "testsrc2=size=640x360:rate=30:duration=1",
            "-c:v", "libx264", "-pix_fmt", "yuv420p", path);
        var device = CreateDevice();
        Assert.NotEqual(0, device);
        try
        {
            using var video = await VideoSource.OpenAsync(path, cacheBytes: 0, mode: HardwareMode.Gpu);
            var first = await video.AcquireGpuFrameAsync(.01, device, default);
            try
            {
                var texture = first.Texture;
                Assert.NotEqual(0, texture);
                Assert.Empty(first.Frame.Bgra);
                var cpu = await video.GetFrameAsync(.01);
                Assert.Equal(cpu.Seconds, first.Seconds);
                Assert.Equal(video.Width * video.Height * 4, cpu.Bgra.Length);
                var cached = await video.AcquireGpuFrameAsync(.02, device, default);
                try
                {
                    Assert.Same(first, cached);
                }
                finally
                {
                    cached.Release();
                }
                using var cancel = new CancellationTokenSource();
                cancel.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    video.AcquireGpuFrameAsync(.8, device, default, cancel.Token));
                foreach (var time in new[] { .8, .34, .9 })
                {
                    var next = await video.AcquireGpuFrameAsync(time, device, default);
                    try
                    {
                        Assert.NotEqual(0, next.Texture);
                        Assert.NotEqual(texture, next.Texture);
                        Assert.Equal((await video.GetFrameAsync(time)).Seconds, next.Seconds);
                        Assert.InRange(video.CachedBytes, 1, 2L * video.Width * video.Height * 4);
                    }
                    finally
                    {
                        next.Release();
                    }
                }
                video.Dispose();
                Assert.Equal(texture, first.Texture);
            }
            finally
            {
                first.Release();
            }
        }
        finally
        {
            if (OperatingSystem.IsMacOS())
            {
                CFRelease(device);
            }
            else
            {
                Marshal.Release(device);
            }
        }
    }

    [Fact]
    public async Task ExpensiveScrubIntervalsSurviveOtherDecoderSurfacesAfterWarmup()
    {
        if (!OperatingSystem.IsMacOS() || Environment.GetEnvironmentVariable("NANOVIDEO_TEST_VIDEOTOOLBOX") != "1")
        {
            return;
        }
        using var input = new AudioFixture();
        var path = Path.Combine(input.DirectoryPath, "gpu-scrub-gop.mp4");
        await EncodeAsync("-f", "lavfi", "-i", "testsrc2=size=640x360:rate=30:duration=4",
            "-c:v", "libx264", "-g", "30", "-sc_threshold", "0", "-bf", "0", "-pix_fmt", "yuv420p", path);
        const int BUDGET = 24 * 1024 * 1024;
        var device = CreateDevice();
        Assert.NotEqual(0, device);
        try
        {
            using var video = await VideoSource.OpenAsync(path, cacheBytes: 0, mode: HardwareMode.Gpu);
            using var neighbors = new VideoFrameNeighborhood(BUDGET);
            for (var i = 0; i < 60 && neighbors.Bytes < BUDGET * 3 / 4; i++)
            {
                await ReadAsync(video, i);
            }
            Assert.InRange(neighbors.Bytes, BUDGET * 3 / 4, BUDGET);
            await ReadAsync(video, 85);
            // Displace all short-lived surfaces with cheap intervals from another cursor.
            using (var other = await VideoSource.OpenAsync(path, cacheBytes: 0, mode: HardwareMode.Gpu))
            {
                await ReadAsync(other, 0);
                await ReadAsync(other, 12);
            }
            var hits = neighbors.Hits;
            await ReadAsync(video, 80);
            Assert.Equal(hits + 1, neighbors.Hits);

            async Task ReadAsync(VideoSource source, int frame)
            {
                var (current, end) = await source.AcquireGpuWindowAsync(frame / 30d, device, default, neighbors: neighbors);
                try
                {
                    Assert.NotEqual(0, current.Texture);
                    Assert.Equal(frame / 30d, current.Seconds, 8);
                    Assert.Equal((frame + 1) / 30d, end, 8);
                    Assert.InRange(neighbors.Bytes, 1, BUDGET);
                }
                finally
                {
                    current.Release();
                }
            }
        }
        finally
        {
            CFRelease(device);
        }
    }

    [Fact]
    public async Task ReverseTextureHitsKeepTheForwardCursorAndReleaseBoundedSurfaces()
    {
        if (!OperatingSystem.IsMacOS() || Environment.GetEnvironmentVariable("NANOVIDEO_TEST_VIDEOTOOLBOX") != "1")
        {
            return;
        }
        using var input = new AudioFixture();
        var path = Path.Combine(input.DirectoryPath, "gpu-neighbors.mp4");
        await EncodeAsync("-f", "lavfi", "-i", "testsrc2=size=640x360:rate=30:duration=2",
            "-c:v", "libx264", "-g", "30", "-pix_fmt", "yuv420p", path);
        const int BUDGET = 4 * 1024 * 1024;
        var device = CreateDevice();
        Assert.NotEqual(0, device);
        try
        {
            using var video = await VideoSource.OpenAsync(path, cacheBytes: 0, mode: HardwareMode.Gpu);
            using var neighbors = new VideoFrameNeighborhood(BUDGET);
            using var tiny = new VideoFrameNeighborhood(1);
            async Task<(double Start, double End)> ReadAsync(double seconds, VideoFrameNeighborhood cache)
            {
                var (current, end) = await video.AcquireGpuWindowAsync(seconds, device, default, neighbors: cache);
                try
                {
                    Assert.NotEqual(0, current.Texture);
                    Assert.Empty(current.Frame.Bgra);
                    var pending = video.NextScrubNeighbor(device, current);
                    if (seconds == .8)
                    {
                        Assert.Equal(end, pending);
                    }
                    else if (seconds is 0 or .78 or .79)
                    {
                        // A reverse hit does not move the cursor and cannot start a read-ahead.
                        Assert.Null(pending);
                    }
                    Assert.Null(video.NextScrubNeighbor(0, current));
                    return (current.Seconds, end);
                }
                finally
                {
                    current.Release();
                }
            }

            await ReadAsync(0, neighbors);
            var latest = await ReadAsync(.8, neighbors);
            Assert.InRange(neighbors.Bytes, 1, BUDGET);
            var seeks = video.RandomSeeks;
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                video.AcquireGpuWindowAsync(.78, device, default, new(true), neighbors));
            var previous = await ReadAsync(.78, neighbors);
            Assert.Equal(23 / 30d, previous.Start, 8);
            Assert.Equal(latest.Start, previous.End);
            Assert.Equal(previous, await ReadAsync(.79, neighbors));
            Assert.Equal(2, neighbors.Hits);
            Assert.Equal(latest, await ReadAsync(.81, neighbors));
            Assert.Equal(seeks, video.RandomSeeks);
            Assert.InRange(neighbors.Bytes, 1, BUDGET);
            await ReadAsync(.34, tiny);
            Assert.Equal(0, tiny.StoredFrames);
            Assert.Equal(0, tiny.Bytes);
            Assert.Equal(0, neighbors.Bytes);
            await ReadAsync(1.2, neighbors);
            Assert.InRange(neighbors.Bytes, 1, BUDGET);
            video.Dispose();
            Assert.Equal(0, neighbors.Bytes);
        }
        finally
        {
            CFRelease(device);
        }
    }

    [Fact]
    public async Task DeviceProofRequiresAnActualDecodedFrame()
    {
        using var input = new AudioFixture();
        var path = Path.Combine(input.DirectoryPath, "device.mp4");
        await EncodeAsync("-f", "lavfi", "-i", "testsrc2=size=640x360:rate=30:duration=1",
            "-c:v", "libx264", "-pix_fmt", "yuv420p", path);
        var required = Environment.GetEnvironmentVariable("NANOVIDEO_TEST_VIDEOTOOLBOX") == "1" ||
            Environment.GetEnvironmentVariable("NANOVIDEO_TEST_D3D11VA") == "1";
        using var source = await VideoSource.OpenAsync(path, mode: required ? HardwareMode.Gpu : HardwareMode.Auto);
        Assert.Null(source.Backend);
        var requests = Enumerable.Range(0, 8).Select(i => source.GetFrameAsync(i / 30d)).ToArray();
        await Task.WhenAll(requests);
        if (required || source.Backend != "CPU")
        {
            Assert.Equal(OperatingSystem.IsMacOS() ? "VideoToolbox" : "D3D11VA", source.Backend);
            Assert.Null(source.FallbackReason);
        }
        else
        {
            Assert.False(string.IsNullOrWhiteSpace(source.FallbackReason));
        }
        for (var i = 0; i < requests.Length; i++)
        {
            Assert.Equal(i / 30d, (await requests[i]).Seconds, 8);
        }
    }

    [Fact]
    public async Task TenBitLumaMatchesSoftwareAtSeeksAndAfterCancellation()
    {
        using var input = new AudioFixture();
        var path = Path.Combine(input.DirectoryPath, "10 位.mp4");
        await EncodeAsync("-f", "lavfi", "-i", "color=0x4287ef:size=640x360:rate=24:duration=1,format=yuv420p10le",
            "-c:v", "libx265", "-preset", "ultrafast", "-x265-params", "log-level=error:pools=2",
            "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709", "-tag:v", "hvc1", path);
        using var cpu = await VideoSource.OpenAsync(path, mode: HardwareMode.Cpu);
        var strict = OperatingSystem.IsMacOS() && Environment.GetEnvironmentVariable("NANOVIDEO_TEST_VIDEOTOOLBOX") == "1";
        using var source = await VideoSource.OpenAsync(path, cacheBytes: 0,
            mode: strict ? HardwareMode.Gpu : HardwareMode.Auto);
        var requests = new[] { .6, .12, .7, .3, .1, .9, .98, .2 };
        var frames = requests.Select(t => source.GetFrameAsync(t)).ToArray();
        using var cancelled = new CancellationTokenSource();
        var pending = source.GetFrameAsync(.55, cancelled.Token);
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        for (var i = 0; i < requests.Length; i++)
        {
            var expected = await cpu.GetFrameAsync(requests[i]);
            var actual = await frames[i];
            Assert.Equal(expected.Seconds, actual.Seconds);
            Assert.Equal(255, actual.Bgra[3]);
            for (var channel = 0; channel < 3; channel++)
            {
                Assert.InRange(Math.Abs(expected.Bgra[channel] - actual.Bgra[channel]), 0, 3);
            }
        }
        Assert.Equal(0, (await source.GetFrameAsync(0)).Seconds);
        Assert.True(source.CachedBytes <= source.Width * source.Height * 8);
        if (strict)
        {
            Assert.Equal("VideoToolbox", source.Backend);
            Assert.Null(source.FallbackReason);
            var device = CreateDevice();
            Assert.NotEqual(0, device);
            try
            {
                var compatible = await source.AcquireGpuFrameAsync(.1, device, default);
                try
                {
                    Assert.Equal(0, compatible.Texture);
                    var reference = await source.GetFrameAsync(.1);
                    Assert.Equal(reference.Seconds, compatible.Seconds);
                    Assert.Equal(reference.Bgra, compatible.Frame.Bgra);
                }
                finally
                {
                    compatible.Release();
                }
            }
            finally
            {
                CFRelease(device);
            }
        }
    }

    [Fact]
    public async Task ProRes4444ReadsRealAlphaOrReportsHardwareIncompatibility()
    {
        using var input = new AudioFixture();
        var path = Path.Combine(input.DirectoryPath, "alpha.mov");
        await EncodeAsync("-f", "lavfi", "-i", "color=red@0.5:size=256x128:duration=0.2,format=yuva444p10le",
            "-c:v", "prores_ks", "-profile:v", "4", "-alpha_bits", "16", path);
        var required = Environment.GetEnvironmentVariable("NANOVIDEO_TEST_VULKAN") == "1";
        using var source = await VideoSource.OpenAsync(path, mode: required ? HardwareMode.Gpu : HardwareMode.Auto);
        var frame = await source.GetFrameAsync(0);
        Assert.InRange(frame.Bgra[3], (byte)124, (byte)131);
        Assert.True(frame.Bgra[2] >= 230);
        if (required)
        {
            Assert.Equal("Vulkan", source.Backend);
        }
        if (source.Backend == "CPU")
        {
            Assert.False(string.IsNullOrWhiteSpace(source.FallbackReason));
        }
    }

    [Fact]
    public async Task WebmAlphaDoesNotUseAnOpaqueVp9Decoder()
    {
        using var input = new AudioFixture();
        var path = Path.Combine(input.DirectoryPath, "alpha.webm");
        await EncodeAsync("-f", "lavfi", "-i", "color=red@0.5:size=128x64:duration=0.2,format=yuva420p",
            "-c:v", "libvpx-vp9", "-auto-alt-ref", "0", path);
        using var source = await VideoSource.OpenAsync(path);
        var frame = await source.GetFrameAsync(0);
        Assert.InRange(frame.Bgra[3], (byte)124, (byte)131);
        Assert.True(frame.Bgra[2] >= 230);
        Assert.Equal("CPU", source.Backend);
        Assert.False(string.IsNullOrWhiteSpace(source.FallbackReason));
    }

    private static async Task EncodeAsync(params string[] arguments)
    {
        var start = new ProcessStartInfo(MediaTools.Resolve("ffmpeg"))
        {
            UseShellExecute = false,
            ArgumentList = { "-nostdin", "-loglevel", "error" }
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }
        using var process = Process.Start(start)!;
        await process.WaitForExitAsync();
        Assert.Equal(0, process.ExitCode);
    }
}
