using System.Diagnostics;
using NanoVideo.Core.Projects;

namespace NanoVideo.Media.Tests;

public sealed class NativeVideoTests
{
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
