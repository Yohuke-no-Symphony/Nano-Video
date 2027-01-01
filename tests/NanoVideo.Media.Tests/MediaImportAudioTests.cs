using NanoVideo.Core.Projects;

namespace NanoVideo.Media.Tests;

public sealed class MediaImportAudioTests
{
    [Fact]
    public async Task ChannelGainAndNormalizationAreSharedAndPreventSourceCopy()
    {
        using var input = new AudioFixture();
        using (var writer = new BinaryWriter(File.OpenWrite(input.Path)))
        {
            writer.Seek(44, SeekOrigin.Begin);
            for (var i = 0; i < 96000; i++)
            {
                writer.Write((short)8192);
                writer.Write((short)-4096);
            }
        }
        var settings = new MediaImportSettings { Channels = AudioChannels.Right, GainDb = -6.020599913279624, NormalizePeak = true };
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Audio, input.Path) { ImportSettings = settings };
        var clip = new Clip(Guid.NewGuid(), "Test", ClipKind.Audio, 0, 2) { AssetId = asset.Id };
        var doc = ProjectDocument.CreateDefault("Audio") with
        {
            Assets = [asset],
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Test", TrackKind.Standard) { Clips = [clip] }] }
        };
        var root = Path.Combine(input.DirectoryPath, "Caches", "Audio");
        var cache = new AudioSourceCache(root);
        using var dry = await cache.LoadAsync(input.Path);
        using var processed = await cache.LoadAsync(input.Path, settings: settings);
        Assert.NotEqual(dry.ContentHash, processed.ContentHash);
        Assert.Equal(.5, processed.Analyze(.5).Energy, 5);
        using var mix = await AudioMix.LoadAsync(doc, a => a.Path, cache: cache);
        Assert.Null(mix.DirectSource(0, 2));
        var frame = new float[2];
        mix.Read(48000, frame);
        Assert.Equal([-.5f, -.5f], frame);
        using var waveform = await new TimelineAnalysisStore(input.DirectoryPath, settings).OpenAsync(input.Path, processed.ContentHash!);
        Array.Clear(frame);
        waveform.ReadSamples(48000, frame);
        Assert.Equal([-.5f, -.5f], frame);
        var pcm = Assert.Single(Directory.GetFiles(root, "stereo-*.f32"));
        var corrupted = await File.ReadAllBytesAsync(pcm);
        Array.Clear(corrupted);
        var temporary = pcm + ".partial";
        await File.WriteAllBytesAsync(temporary, corrupted);
        File.SetLastWriteTimeUtc(temporary, DateTime.UtcNow.AddDays(-1));
        File.Move(temporary, pcm, true);
        using var rebuilt = await new TimelineAnalysisStore(input.DirectoryPath, settings).OpenAsync(input.Path);
        Array.Clear(frame);
        rebuilt.ReadSamples(48000, frame);
        Assert.Equal([-.5f, -.5f], frame);
    }

    [Fact]
    public async Task HighQualityResamplingKeepsNativeRateForIndependentSpectrum()
    {
        using var input = new AudioFixture(1);
        using (var header = new BinaryWriter(File.OpenWrite(input.Path)))
        {
            header.Seek(24, SeekOrigin.Begin);
            header.Write(24000);
            header.Write(96000);
        }
        var settings = new MediaImportSettings { Resampling = ResampleQuality.High };
        var root = Path.Combine(input.DirectoryPath, "Caches");
        var cache = new AudioSourceCache(Path.Combine(root, "audio"));
        using var processed = await cache.LoadAsync(input.Path, settings: settings);
        Assert.Equal(2, processed.DurationSeconds, 4);
        Assert.True(processed.Analyze(.5).Energy > .1);
        var spectrum = await DualWindowSpectrum.LoadCachedAsync(input.Path, new FrameRate(12),
            Path.Combine(root, "spectrum"), null, default, settings, cache);
        Assert.Equal(2, spectrum.DurationSeconds, 4);
        Assert.Single(Directory.GetFiles(Path.Combine(root, "audio"), "stereo-24000-*.f32"));
        Assert.Single(Directory.GetFiles(Path.Combine(root, "audio"), "stereo-48000-*.f32"));
    }
}
