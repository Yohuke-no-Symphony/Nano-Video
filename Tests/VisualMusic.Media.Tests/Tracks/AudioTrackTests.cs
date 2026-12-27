namespace VisualMusic.Media.Tests;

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
        var master = new AudioTrack(Guid.NewGuid(), first);
        var drums = new AudioTrack(Guid.NewGuid(), second, 1);
        Assert.Single(Directory.GetFiles(root, "*.f32"));
        Assert.True(master.Analyze(0.5).Energy > 0);
        Assert.Equal(0, drums.Analyze(0.5).Energy);
        Assert.Equal(0, master.Analyze(1.5).Energy);
        Assert.Equal(master.Analyze(0.5).Energy, drums.Analyze(1.5).Energy);
        first.Dispose();
        Assert.True(drums.Analyze(1.5).Energy > 0);
        Assert.Equal(0.5, (drums with { OffsetSeconds = -0.5 }).ToSourceTime(0));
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
