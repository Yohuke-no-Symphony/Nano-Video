using VisualMusic.Media;
using VisualMusic.Media.Tests;

namespace VisualMusic.Export.Tests;

public sealed class ParallelRenderTests
{
    [Fact]
    public async Task FinishesPendingWorkAndPreservesExistingFileOnLaterFrameFailure()
    {
        using var fixture = new AudioFixture(.25);
        var destination = Path.Combine(fixture.DirectoryPath, "old.mp4");
        await File.WriteAllTextAsync(destination, "old");
        var pending = 0;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => FfmpegVideoWriter.ExportAsync(
            MediaTools.Resolve("ffmpeg"), destination, fixture.Path, new("失败重试", 320, 180, new(60)), .25,
            async (frame, cancel) =>
            {
                Interlocked.Increment(ref pending);
                try
                {
                    if (frame.FrameIndex == 0)
                    {
                        await started.Task.WaitAsync(TimeSpan.FromSeconds(10), cancel);
                        return new byte[320 * 180 * 4];
                    }
                    if (frame.FrameIndex == 1)
                    {
                        started.SetResult();
                        throw new InvalidDataException("测试帧失败");
                    }
                    await Task.Delay(Timeout.Infinite, cancel);
                    return ReadOnlyMemory<byte>.Empty;
                }
                finally
                {
                    Interlocked.Decrement(ref pending);
                }
            }, options: new(Overwrite: true), parallelism: 3));
        Assert.Equal("测试帧失败", error.Message);
        Assert.Equal(0, Volatile.Read(ref pending));
        Assert.Equal("old", await File.ReadAllTextAsync(destination));
        Assert.Empty(Directory.GetFiles(fixture.DirectoryPath, ".visualmusic-*"));
    }
}
