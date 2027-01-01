namespace NanoVideo.Media.Tests;

public sealed class AudioTrackTests
{
    [Fact]
    public async Task ReusesDecodedContentWithoutSharingTrackPositionOrHandleLifetime()
    {
        using var input = new AudioFixture();
        var root = Path.Combine(input.DirectoryPath, "cache");
        var cache = new AudioSourceCache(root);
        var loads = await Task.WhenAll(cache.LoadAsync(input.Path), cache.LoadAsync(input.Path));
        using var first = loads[0];
        using var second = loads[1];
        var unshifted = new AudioTrack(Guid.NewGuid(), first);
        var shiftedTrack = new AudioTrack(Guid.NewGuid(), second, 1);
        Assert.Single(Directory.GetFiles(root, "*.f32"));
        Assert.True(unshifted.Analyze(0.5).Energy > 0);
        Assert.Equal(0, shiftedTrack.Analyze(0.5).Energy);
        Assert.Equal(0, unshifted.Analyze(1.5).Energy);
        Assert.Equal(unshifted.Analyze(0.5).Energy, shiftedTrack.Analyze(1.5).Energy);
        first.Dispose();
        Assert.True(shiftedTrack.Analyze(1.5).Energy > 0);
        Assert.Equal(0.5, (shiftedTrack with { OffsetSeconds = -0.5 }).ToSourceTime(0).TotalSeconds);
    }

    [Fact]
    public async Task ReopensCompleteCacheAndRebuildsTruncationOrChangedSource()
    {
        using var input = new AudioFixture();
        var root = Path.Combine(input.DirectoryPath, "cache");
        var cache = new AudioSourceCache(root);
        using (var original = await cache.LoadAsync(input.Path))
        {
            Assert.Equal(2, original.DurationSeconds);
        }

        var file = Assert.Single(Directory.GetFiles(root, "*.f32"));
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddHours(-1));
        var saved = File.GetLastWriteTimeUtc(file);
        using (var reopened = await new AudioSourceCache(root).LoadAsync(input.Path))
        {
            Assert.Equal(saved, File.GetLastWriteTimeUtc(file));
        }
        await File.WriteAllBytesAsync(file, [0, 0, 0, 0]);
        using var restored = await cache.LoadAsync(input.Path);
        Assert.Equal(2, restored.DurationSeconds);
        using var silent = new AudioFixture(silent: true);
        File.Copy(silent.Path, input.Path, overwrite: true);
        using var changed = await cache.LoadAsync(input.Path);
        Assert.Equal(0, changed.Analyze(0.5).Energy);
        Assert.True(restored.Analyze(0.5).Energy > 0);
        Assert.Equal(2, Directory.GetFiles(root, "*.f32").Length);
        Assert.Empty(Directory.GetFiles(root, "*.tmp"));
    }
}
