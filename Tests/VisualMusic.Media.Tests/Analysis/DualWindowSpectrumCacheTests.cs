using VisualMusic.Core.Projects;

namespace VisualMusic.Media.Tests.Analysis;

public sealed class DualWindowSpectrumCacheTests : IProgress<SpectrumProgress>
{
    private readonly List<SpectrumProgress> reports = [];
    private CancellationTokenSource? cancelOnProgress;

    void IProgress<SpectrumProgress>.Report(SpectrumProgress value)
    {
        reports.Add(value);
        if (value is { Stage: SpectrumStage.Transforming, CompletedFrames: > 0 })
        {
            cancelOnProgress?.Cancel();
        }
    }

    [Fact]
    public async Task ReportsCompletedFramesInOrderAndSkipsAnalysisWhenReopened()
    {
        using var input = new AudioFixture(5.125);
        var root = Path.Combine(input.DirectoryPath, "cache");
        var rate = new FrameRate(60000, 1001);
        var spectrum = await DualWindowSpectrum.LoadCachedAsync(input.Path, rate, root, this, CancellationToken.None);
        Assert.Equal([SpectrumStage.CheckingCache, SpectrumStage.Decoding, SpectrumStage.Transforming,
            SpectrumStage.Normalizing, SpectrumStage.Saving], reports.Select(item => item.Stage).Distinct());
        var frames = reports.Where(item => item.Stage == SpectrumStage.Transforming).ToArray();
        Assert.All(frames, item => Assert.Equal(spectrum.FrameCount, item.TotalFrames));
        Assert.Equal(0, frames[0].CompletedFrames);
        Assert.Equal(spectrum.FrameCount, frames[^1].CompletedFrames);
        Assert.InRange(frames.Length, 3, 101);
        Assert.True(frames.Zip(frames.Skip(1)).All(pair => pair.First.CompletedFrames < pair.Second.CompletedFrames));

        reports.Clear();
        var reopened = await DualWindowSpectrum.LoadCachedAsync(input.Path, rate, root, this, CancellationToken.None);
        Assert.Equal(SpectrumStage.CheckingCache, Assert.Single(reports).Stage);
        Assert.Equal(spectrum.SpectrumAt(1.5), reopened.SpectrumAt(1.5));
    }

    [Fact]
    public async Task CancellationDuringAnalysisDoesNotPublishPartialResultsOrBlockRetry()
    {
        using var input = new AudioFixture(4);
        using var cancellation = new CancellationTokenSource();
        cancelOnProgress = cancellation;
        var root = Path.Combine(input.DirectoryPath, "cache");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            DualWindowSpectrum.LoadCachedAsync(input.Path, new(60), root, this, cancellation.Token));
        Assert.Empty(Directory.GetFiles(root));
        Assert.DoesNotContain(reports, item => item.Stage is SpectrumStage.Normalizing or SpectrumStage.Saving);
        var retry = await DualWindowSpectrum.LoadCachedAsync(input.Path, new(60), root);
        Assert.Equal(240, retry.FrameCount);
        Assert.Single(Directory.GetFiles(root));
    }

    [Fact]
    public async Task ReusesByContentAndSeparatesFrameRatesAndChangedSources()
    {
        using var input = new AudioFixture();
        var root = Path.Combine(input.DirectoryPath, "cache");
        var rate = new FrameRate(30000, 1001);
        var first = await DualWindowSpectrum.LoadCachedAsync(input.Path, rate, root);
        var path = Assert.Single(Directory.GetFiles(root));
        var copy = Path.Combine(input.DirectoryPath, "副本.wav");
        File.Copy(input.Path, copy);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-1));
        var saved = File.GetLastWriteTimeUtc(path);
        var reopened = await DualWindowSpectrum.LoadCachedAsync(copy, rate, root);
        Assert.Equal(saved, File.GetLastWriteTimeUtc(path));
        Assert.Equal(first.DurationSeconds, reopened.DurationSeconds);
        Assert.Equal(first.SpectrumAt(.5), reopened.SpectrumAt(.5));
        Assert.Equal(first.LevelsAt(.5), reopened.LevelsAt(.5));
        Assert.Single(Directory.GetFiles(root));

        var other = await DualWindowSpectrum.LoadCachedAsync(copy, new(30), root);
        Assert.Equal(first.FrameCount, other.FrameCount);
        Assert.Equal(2, Directory.GetFiles(root).Length);
        using var silent = new AudioFixture(silent: true);
        var timestamp = File.GetLastWriteTimeUtc(copy);
        File.Copy(silent.Path, copy, overwrite: true);
        File.SetLastWriteTimeUtc(copy, timestamp);
        var changed = await DualWindowSpectrum.LoadCachedAsync(copy, rate, root);
        Assert.All(changed.SpectrumAt(.5), value => Assert.Equal(0, value));
        Assert.True(first.SpectrumAt(.5).Max() > .5f);
        Assert.Equal(3, Directory.GetFiles(root).Length);
    }

    [Fact]
    public async Task RepairsTruncationAndSameLengthChangesToHeaderPayloadAndChecksum()
    {
        using var input = new AudioFixture(.25);
        var root = Path.Combine(input.DirectoryPath, "cache");
        var original = await DualWindowSpectrum.LoadCachedAsync(input.Path, new(60), root);
        var path = Assert.Single(Directory.GetFiles(root));
        var expected = await File.ReadAllBytesAsync(path);
        foreach (var offset in new[] { 0, expected.Length / 2, expected.Length - 1, -1 })
        {
            var damaged = expected.ToArray();
            if (offset < 0)
            {
                damaged = damaged[..12];
            }
            else
            {
                damaged[offset] ^= 1;
            }
            await File.WriteAllBytesAsync(path, damaged);
            var result = await DualWindowSpectrum.LoadCachedAsync(input.Path, new(60), root);
            Assert.Equal(original.SpectrumAt(.1), result.SpectrumAt(.1));
            Assert.Equal(original.LevelsAt(.1), result.LevelsAt(.1));
            Assert.Equal(expected, await File.ReadAllBytesAsync(path));
        }
        Assert.Single(Directory.GetFiles(root));
    }

    [Fact]
    public async Task RejectsValidCacheCopiedFromAnotherKey()
    {
        using var input = new AudioFixture();
        using var silent = new AudioFixture(silent: true);
        var root = Path.Combine(input.DirectoryPath, "cache");
        var first = await DualWindowSpectrum.LoadCachedAsync(input.Path, new(60), root);
        var path = Assert.Single(Directory.GetFiles(root));
        await DualWindowSpectrum.LoadCachedAsync(silent.Path, new(60), root);
        var wrong = Assert.Single(Directory.GetFiles(root), other => other != path);
        File.Copy(wrong, path, overwrite: true);
        var restored = await DualWindowSpectrum.LoadCachedAsync(input.Path, new(60), root);
        Assert.True(restored.SpectrumAt(.5).Max() > .5f);
        Assert.Equal(first.SpectrumAt(.5), restored.SpectrumAt(.5));
    }

    [Fact]
    public async Task ConcurrentLoadsPublishOneCompleteFileAndCancellationPreservesIt()
    {
        using var input = new AudioFixture();
        var root = Path.Combine(input.DirectoryPath, "cache");
        var pending = Enumerable.Range(0, 5).Select(_ => DualWindowSpectrum.LoadCachedAsync(input.Path, new(60), root));
        var spectra = await Task.WhenAll(pending);
        var path = Assert.Single(Directory.GetFiles(root));
        var valid = await File.ReadAllBytesAsync(path);
        Assert.All(spectra, x => Assert.Equal(spectra[0].SpectrumAt(.5), x.SpectrumAt(.5)));
        var sample = spectra[0].SpectrumAt(.5);
        Array.Clear(sample);
        Assert.True(spectra[0].SpectrumAt(.5).Max() > .5f);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            DualWindowSpectrum.LoadCachedAsync(input.Path, new(60), root, cancellation.Token));
        Assert.Equal(valid, await File.ReadAllBytesAsync(path));
        Assert.Single(Directory.GetFiles(root));
    }
}
