using System.Text.Json;
using NanoVideo.Core.Projects;
using NanoVideo.Media;
using NanoVideo.Media.Tests;

namespace NanoVideo.Export.Tests;

public sealed class ExportBufferTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PaddedOverlapAndTightSerialWritesDecodeIdentically(bool alpha)
    {
        using var folder = new AudioFixture();
        // Deliberately leave the BGRA stride unaligned and vary both color and alpha at the right edge.
        var document = new ProjectDocument("Buffer", 130, 74, new(24000, 1001));
        var settings = VideoExportSettings.From(document) with
        {
            EncodeMode = HardwareMode.Cpu,
            Codec = alpha ? VideoCodec.ProRes4444 : VideoCodec.H264,
            Container = alpha ? VideoContainer.Mov : VideoContainer.Mp4,
            Alpha = alpha, Audio = AudioExportMode.None
        };
        var options = new VideoExportOptions(MediaTools.Resolve("ffprobe"), Settings: settings);
        var size = document.Width * document.Height * 4;
        async Task<byte[]> DecodeAsync(string name, ExportBufferPlan plan, ExportProfile? profile = null)
        {
            var output = Path.Combine(folder.DirectoryPath, name + settings.Container.Extension());
            var buffers = plan.Allocate(size);
            var report = await FfmpegVideoWriter.ExportVerifiedAsync(MediaTools.Resolve("ffmpeg"), output,
                null, document, .5, (frame, _) =>
                {
                    var buffer = buffers[frame.FrameIndex % buffers.Length];
                    Assert.Equal(size + plan.PaddingBytes, buffer.Length);
                    Assert.True(buffer.AsSpan(size).IndexOfAnyExcept((byte)0) < 0);
                    for (var i = 0; i < size; i += 4)
                    {
                        buffer[i] = (byte)(i + frame.FrameIndex);
                        buffer[i + 1] = (byte)(i / 4 + frame.FrameIndex * 11);
                        buffer[i + 2] = (byte)(i / 32 - frame.FrameIndex * 7);
                        buffer[i + 3] = alpha ? (byte)(i / 4 + frame.FrameIndex * 17) : byte.MaxValue;
                    }
                    return Task.FromResult<ReadOnlyMemory<byte>>(buffer);
                }, null, default, options, plan, profile);
            Assert.Equal(12, report.FrameCount);
            Assert.Equal(document.FrameRate, report.FrameRate);
            var raw = Path.ChangeExtension(output, "bgra");
            await ExportTools.RunAsync("ffmpeg", "-v", "error", "-i", output, "-map", "0:v",
                "-pix_fmt", "bgra", "-f", "rawvideo", raw);
            var decoded = await File.ReadAllBytesAsync(raw);
            Assert.Equal(12 * size, decoded.Length);
            return decoded;
        }

        var baseline = await DecodeAsync("serial", new(1));
        var plan = ExportBufferPlan.ForWorker(size, false, long.MaxValue, 4);
        var profile = new ExportProfile(folder.DirectoryPath);
        var overlapped = await DecodeAsync("overlap", plan, profile);
        Assert.True(baseline.AsSpan().SequenceEqual(overlapped));
        profile.Save(plan);
        var file = Assert.Single(Directory.GetFiles(folder.DirectoryPath, "export-*.json"));
        using var trace = JsonDocument.Parse(await File.ReadAllBytesAsync(file));
        var result = trace.RootElement;
        Assert.Equal(12, result.GetProperty("writtenFrames").GetInt64());
        Assert.Equal(2, result.GetProperty("bufferCount").GetInt32());
        Assert.Equal(1, result.GetProperty("parallelism").GetInt32());
        Assert.Equal(16, result.GetProperty("paddingBytes").GetInt32());
        Assert.True(result.GetProperty("framesMs").GetDouble() >= result.GetProperty("writeMs").GetDouble());
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(16)]
    public async Task PublicRenderersStillRequireTheExactPixelCount(int extra)
    {
        using var folder = new AudioFixture();
        var path = Path.Combine(folder.DirectoryPath, "preserve.mp4");
        await File.WriteAllTextAsync(path, "old");
        var pixels = new byte[128 * 72 * 4 + extra];
        await Assert.ThrowsAsync<InvalidDataException>(() => FfmpegVideoWriter.ExportAsync(MediaTools.Resolve("ffmpeg"),
            path, null, new("Buffer", 128, 72, new(24)), .25, (_, _) => Task.FromResult<ReadOnlyMemory<byte>>(pixels),
            options: new(EncodeMode: HardwareMode.Cpu, Overwrite: true)));
        Assert.Equal("old", await File.ReadAllTextAsync(path));
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder.DirectoryPath, ".nanovideo-*"));
    }
}
