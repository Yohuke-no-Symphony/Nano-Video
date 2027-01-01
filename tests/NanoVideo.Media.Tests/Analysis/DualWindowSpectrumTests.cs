using System.Buffers.Binary;
using System.Diagnostics;
using Xunit.Abstractions;

namespace NanoVideo.Media.Tests.Analysis;

public sealed class DualWindowSpectrumTests(ITestOutputHelper output)
{
    [Fact]
    public async Task PreservesOutOfPhaseStereoAndReturnsTheSameFrameOnSeek()
    {
        using var fixture = new AudioFixture();
        var wave = await File.ReadAllBytesAsync(fixture.Path);
        // Summing the channels cancels the signal. Combine their power in the frequency domain.
        for (var i = 46; i < wave.Length; i += 4)
        {
            var sample = BinaryPrimitives.ReadInt16LittleEndian(wave.AsSpan(i));
            BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(i), (short)-sample);
        }
        await File.WriteAllBytesAsync(fixture.Path, wave);
        var spectrum = await DualWindowSpectrum.LoadAsync(fixture.Path, new(30000, 1001));
        Assert.Equal(60, spectrum.FrameCount);
        var first = spectrum.SpectrumAt(0.5);
        Assert.Equal(96, first.Length);
        Assert.InRange(first.Max(), 0.5f, 1);
        Assert.True(spectrum.LevelsAt(0.5)[1] > 0.65f);
        Assert.All(spectrum.SpectrumAt(1.5), x => Assert.Equal(0, x));
        Assert.Equal(first, spectrum.SpectrumAt(0.5));
        Assert.All(spectrum.SpectrumAt(-1), x => Assert.Equal(0, x));
        Assert.All(spectrum.LevelsAt(2), x => Assert.Equal(0, x));
    }

    [Fact]
    public async Task DoesNotAmplifySilenceAtBoundaries()
    {
        using var fixture = new AudioFixture(0.125, true);
        var spectrum = await DualWindowSpectrum.LoadAsync(fixture.Path, new(60));
        Assert.Equal(8, spectrum.FrameCount);
        for (var frame = 0; frame < spectrum.FrameCount; frame++)
        {
            Assert.All(spectrum.SpectrumAt(frame / 60d), x => Assert.Equal(0, x));
            Assert.All(spectrum.LevelsAt(frame / 60d), x => Assert.Equal(0, x));
        }
    }

    [Fact]
    public async Task HonorsCancellationBeforeStartingMediaTools()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            DualWindowSpectrum.LoadAsync("unused.wav", new(60), cancellation.Token));
    }

    [SpectrumReferenceFact]
    public async Task ComparesEveryBandAndEnvelopeWithTheLocalReference()
    {
        var cache = Directory.CreateTempSubdirectory("NanoVideo-spectrum-");
        try
        {
            await CompareLocalReference(cache.FullName);
        }
        finally
        {
            cache.Delete(true);
        }
    }

    private async Task CompareLocalReference(string cache)
    {
        var audio = Environment.GetEnvironmentVariable("NANOVIDEO_SPECTRUM_AUDIO")!;
        var timer = Stopwatch.StartNew();
        var cold = await DualWindowSpectrum.LoadCachedAsync(audio, new(60), cache);
        var coldSeconds = timer.Elapsed.TotalSeconds;
        timer.Restart();
        var spectrum = await DualWindowSpectrum.LoadCachedAsync(audio, new(60), cache);
        timer.Stop();
        Assert.Equal(cold.FrameCount, spectrum.FrameCount);
        Assert.Equal(cold.DurationSeconds, spectrum.DurationSeconds);
        var reference = await File.ReadAllBytesAsync(Environment.GetEnvironmentVariable("NANOVIDEO_SPECTRUM_FEATURES")!);
        Assert.Equal(spectrum.FrameCount * 100 * sizeof(float), reference.Length);
        var squared = 0d;
        var peak = 0d;
        for (var frame = 0; frame < spectrum.FrameCount; frame++)
        {
            var bands = spectrum.SpectrumAt(frame / 60d);
            var levels = spectrum.LevelsAt(frame / 60d);
            for (var channel = 0; channel < 100; channel++)
            {
                var expected = BinaryPrimitives.ReadSingleLittleEndian(reference.AsSpan((frame * 100 + channel) * sizeof(float)));
                var actual = channel < 96 ? bands[channel] : levels[channel - 96];
                var error = Math.Abs(actual - expected);
                squared += error * error;
                peak = Math.Max(peak, error);
            }
        }
        var rms = Math.Sqrt(squared / (spectrum.FrameCount * 100));
        output.WriteLine($"{spectrum.FrameCount} frames, RMS={rms:E5}, max={peak:E5}, cold={coldSeconds:F3}s, hot={timer.Elapsed.TotalSeconds:F3}s");
        Assert.InRange(rms, 0, 0.0001);
        Assert.InRange(peak, 0, 0.01);
    }
}
