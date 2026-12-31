using System.Diagnostics;
using System.Security.Cryptography;
using Xunit.Abstractions;

namespace NanoVideo.Media.Tests.Analysis;

public sealed class TimelineAnalysisTests(ITestOutputHelper output)
{
    private const int BLOCK = TimelineAudioSource.BLOCK_SAMPLES;
    private const int HOP = TimelineAudioBlock.HOP;

    [Fact]
    public async Task ReusesStereoAndSourceDigestWithIndependentLeasesAndExactTailSamples()
    {
        using var input = new AudioFixture();
        var root = Path.Combine(input.DirectoryPath, "Caches", "audio");
        var cache = new AudioSourceCache(root);
        using var mono = await cache.LoadAsync(input.Path);
        var hash = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(input.Path)));
        Assert.Equal(hash, mono.ContentHash);
        using var stereo = await cache.LoadPcmAsync(input.Path, true, CancellationToken.None);
        var store = new TimelineAnalysisStore(input.DirectoryPath);
        using var first = await store.OpenAsync(input.Path);
        Assert.Equal(96000, first.SampleCount);
        Assert.EndsWith(hash, first.Key);
        Assert.Equal(2, Directory.GetFiles(root, "*.f32").Length);
        var saved = input.Path + ".moved";
        File.Move(input.Path, saved);
        using var second = await store.OpenAsync(input.Path, hash);
        Assert.Equal(first.Key, second.Key);
        stereo.Dispose();
        first.Dispose();
        var samples = new float[8];
        second.ReadSamples(-2, samples);
        Assert.Equal([0f, 0, 0, 0, 0, 0], samples[..6]);
        Assert.True(samples[6] > 0);
        Assert.Equal(samples[6], samples[7]);
        second.ReadSamples(long.MaxValue, samples);
        Assert.All(samples, sample => Assert.Equal(0, sample));
        Assert.Throws<ArgumentException>(() => second.ReadSamples(0, new float[3]));
        using var silent = new AudioFixture(silent: true);
        File.Copy(silent.Path, input.Path);
        using var changed = await store.OpenAsync(input.Path);
        Assert.NotEqual(second.Key, changed.Key);
    }

    [Fact]
    public async Task RechecksSourceWhenStereoIsMissingAndRejectsStalePreviewIdentity()
    {
        using var input = new AudioFixture();
        using var mono = await new AudioSourceCache(Path.Combine(input.DirectoryPath, "Caches", "audio"))
            .LoadAsync(input.Path);
        var store = new TimelineAnalysisStore(input.DirectoryPath);
        using var silence = new AudioFixture(silent: true);
        File.Copy(silence.Path, input.Path, overwrite: true);
        await Assert.ThrowsAsync<IOException>(() => store.OpenAsync(input.Path, mono.ContentHash!));
        using var actual = await store.OpenAsync(input.Path);
        Assert.False(actual.Key.EndsWith(mono.ContentHash!, StringComparison.Ordinal));
    }

    [Fact]
    public async Task RandomAccessPreservesStereoExtremaAndShortTailWithoutBuildingOtherBlocks()
    {
        using var input = new AudioFixture((BLOCK * 2 + 13d) / 48000, true);
        Write(input, BLOCK * 2, 13, i => i == 12 ? (0.75, -0.25) : (0.125, 0.125));
        using var source = await new TimelineAnalysisStore(input.DirectoryPath).OpenAsync(input.Path);
        Assert.Equal(3, source.BlockCount);
        var tail = await source.ReadAsync(2, false);
        Assert.Equal(2 * BLOCK, tail.FirstSample);
        Assert.Equal(13, tail.SampleCount);
        Assert.True(tail.WasBuilt);
        Assert.False(source.HasBlock(0, false));
        Assert.False(source.HasBlock(1, false));
        Assert.False(source.HasBlock(2, true));
        var minimum = float.PositiveInfinity;
        var maximum = float.NegativeInfinity;
        tail.Accumulate(0, tail.FirstSample, ref minimum, ref maximum);
        Assert.True(float.IsPositiveInfinity(minimum));
        tail.Accumulate(tail.FirstSample, long.MaxValue, ref minimum, ref maximum);
        Assert.Equal(-.25, minimum);
        Assert.Equal(.75, maximum);
        var samples = new float[6];
        source.ReadSamples(source.SampleCount - 1, samples);
        Assert.Equal([.75f, -.25f, 0, 0, 0, 0], samples);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => source.ReadAsync(3, false));
    }

    [Fact]
    public async Task MatchesOppositePhaseTonesAcrossAllThreeWindowsAndKeepsSilenceDark()
    {
        using var input = new AudioFixture(3, true);
        double[] tones = [80, 500, 937.5, 3000, 12000, 18000];
        for (var i = 0; i < tones.Length; i++)
        {
            var frequency = tones[i];
            Write(input, i * 20000, 20000, frame =>
            {
                var sample = 0.5 * Math.Sin(Math.Tau * frequency * frame / 48000);
                return (sample, -sample);
            });
        }
        var store = new TimelineAnalysisStore(input.DirectoryPath);
        using var source = await store.OpenAsync(input.Path);
        var timer = Stopwatch.StartNew();
        var spectrum = await source.ReadAsync(0, true);
        var cold = timer.Elapsed.TotalMilliseconds;
        Assert.False(source.HasBlock(0, false));
        timer.Restart();
        var cached = await source.ReadAsync(0, true);
        var warm = timer.Elapsed.TotalMilliseconds;
        output.WriteLine($"3 s, FFT {cold:F2} ms, reopen {warm:F2} ms, {spectrum.ByteSize} bytes");
        Assert.True(spectrum.WasBuilt);
        Assert.False(cached.WasBuilt);
        Assert.True(spectrum.Data.SequenceEqual(cached.Data));
        if (OperatingSystem.IsMacOS())
        {
            using var plan = AccelerateFft.TryCreate(8192);
            if (plan is not null)
            {
                var managed = new TimelineAudioBlock(0, spectrum.SampleCount, true, true);
                TimelineAudioAnalyzer.Build(source, managed, CancellationToken.None, allowAcceleration: false);
                var error = 0;
                for (var i = 0; i < managed.ByteSize; i++)
                {
                    error = Math.Max(error, Math.Abs(managed.Data[i] - spectrum.Data[i]));
                }
                output.WriteLine($"Accelerate vs managed FFT, maximum byte difference {error}");
                Assert.InRange(error, 0, 1);
            }
        }
        var peaks = new List<byte>();
        for (var i = 0; i < tones.Length; i++)
        {
            var column = Column(spectrum, i * 20000 + 10000);
            var maximum = column.Max();
            var frequency = TimelineAudioBlock.Frequency(Array.IndexOf(column, maximum));
            output.WriteLine($"{tones[i]} Hz -> {frequency:F1} Hz, level {maximum}");
            Assert.InRange(frequency / tones[i], .94, 1.06);
            Assert.InRange((int)maximum, 218, 247);
            peaks.Add(maximum);
        }
        Assert.True(peaks.Max() - peaks.Min() < 18);
        Assert.All(Column(spectrum, 132000), value => Assert.Equal(0, value));
    }

    [Fact]
    public async Task SweepTracksFrequencyAndZoomMergesEveryPeakOnTheSourceGrid()
    {
        using var input = new AudioFixture(6, true);
        const double START_HZ = 80;
        const double OCTAVES_PER_SECOND = 1.25;
        var rate = Math.Log(2) * OCTAVES_PER_SECOND;
        Write(input, 0, BLOCK, frame =>
        {
            var phase = Math.Tau * START_HZ * (Math.Exp(frame * rate / 48000) - 1) / rate;
            return (.5 * Math.Sin(phase), .25 * Math.Cos(phase));
        });
        var store = new TimelineAnalysisStore(input.DirectoryPath);
        var timer = Stopwatch.StartNew();
        using var source = await store.OpenAsync(input.Path);
        var pcm = timer.Elapsed.TotalMilliseconds;
        timer.Restart();
        var wave = await source.ReadAsync(0, false);
        var waveTime = timer.Elapsed.TotalMilliseconds;
        timer.Restart();
        var spectrum = await source.ReadAsync(0, true);
        var spectrumTime = timer.Elapsed.TotalMilliseconds;
        timer.Restart();
        var hot = await source.ReadAsync(0, true);
        var hotTime = timer.Elapsed.TotalMilliseconds;
        output.WriteLine($"48 kHz, {BLOCK} frames: decode {pcm:F2} ms, waveform {waveTime:F2} ms, " +
            $"spectrum {spectrumTime:F2} ms, reload {hotTime:F2} ms, payload {wave.ByteSize + spectrum.ByteSize} B");
        Assert.False(hot.WasBuilt);
        for (var sample = HOP * 32; sample < BLOCK - 4096; sample += HOP * 31)
        {
            var expected = START_HZ * Math.Exp(sample * rate / 48000);
            var column = Column(spectrum, sample);
            var actual = TimelineAudioBlock.Frequency(Array.IndexOf(column, column.Max()));
            Assert.InRange(actual / expected, .91, 1.09);
        }
        foreach (var (first, end) in new[] { (0, BLOCK), (HOP * 3, HOP * 257), (BLOCK - HOP * 17, BLOCK) })
        {
            var samples = new float[(end - first) * 2];
            source.ReadSamples(first, samples);
            var minimum = float.PositiveInfinity;
            var maximum = float.NegativeInfinity;
            wave.Accumulate(first, end, ref minimum, ref maximum);
            Assert.Equal(samples.Min(), minimum);
            Assert.Equal(samples.Max(), maximum);
            var expected = new byte[TimelineAudioBlock.BINS];
            for (var sample = first; sample < end; sample += HOP)
            {
                var column = Column(spectrum, sample);
                for (var row = 0; row < expected.Length; row++)
                {
                    expected[row] = Math.Max(expected[row], column[row]);
                }
            }
            var merged = new byte[TimelineAudioBlock.BINS];
            hot.Accumulate(first, end, merged);
            Assert.Equal(expected, merged);
        }
    }

    [Fact]
    public async Task DistinguishesAdjacentBassTonesAround110And131Hz()
    {
        using var input = new AudioFixture(.5, true);
        Write(input, 0, 24000, i =>
        {
            var t = Math.Tau * i / 48000;
            var sample = .4 * Math.Sin(t * 110) + .4 * Math.Sin(t * 131);
            return (sample, -sample);
        });
        using var source = await new TimelineAnalysisStore(input.DirectoryPath).OpenAsync(input.Path);
        var spectrum = await source.ReadAsync(0, true);
        var column = Column(spectrum, 12000);
        var peaks = Enumerable.Range(1, column.Length - 2)
            .Where(i => column[i] > column[i - 1] && column[i] >= column[i + 1] && column[i] > 200)
            .OrderByDescending(i => column[i]).Take(2).Order().ToArray();
        Assert.Equal(2, peaks.Length);
        var lower = TimelineAudioBlock.Frequency(peaks[0]);
        var upper = TimelineAudioBlock.Frequency(peaks[1]);
        var valley = column[peaks[0]..peaks[1]].Min();
        var contrast = Math.Min(column[peaks[0]], column[peaks[1]]) - valley;
        output.WriteLine($"110 + 131 Hz -> {lower:F2}, {upper:F2} Hz; valley depth {contrast * 96d / 255:F2} dB");
        Assert.InRange(lower, 106, 114);
        Assert.InRange(upper, 127, 135);
        Assert.True(contrast >= 12);
    }

    [Fact]
    public async Task ResolvesTwoHighFrequencyAttacksThirtyMillisecondsApart()
    {
        using var input = new AudioFixture(.5, true);
        const int FIRST = 48 * HOP;
        const int SECOND = FIRST + 1440;
        Write(input, FIRST, 1, _ => (.875, -.875));
        Write(input, SECOND, 1, _ => (.875, -.875));
        using var source = await new TimelineAnalysisStore(input.DirectoryPath).OpenAsync(input.Path);
        var spectrum = await source.ReadAsync(0, true);
        var rows = Enumerable.Range(0, TimelineAudioBlock.BINS)
            .Where(i => TimelineAudioBlock.Frequency(i) >= 6000).ToArray();
        var levels = Enumerable.Range(0, 9).Select(i =>
        {
            var column = Column(spectrum, FIRST + i * HOP);
            return rows.Max(row => column[row]);
        }).ToArray();
        output.WriteLine($"30 ms transient pair, above 6 kHz: {string.Join(", ", levels)}");
        Assert.True(levels[0] > levels[1]);
        Assert.Equal(0, levels[3]);
        Assert.True(levels[6] > levels[5] && levels[6] > levels[7]);
    }

    [Fact]
    public async Task JumpsDirectlyToTheLastBlockOfSparsePcmWithoutScanningEarlierSamples()
    {
        using var input = new AudioFixture(.1, true);
        // APFS supports sparse writes. On other file systems, test tail seeks without allocating gigabytes of samples.
        long count = OperatingSystem.IsMacOS() ? 2L * 3600 * 48000 : 3L * BLOCK + 77;
        var path = Path.Combine(input.DirectoryPath, $"stereo-48000-v2-sparse.{count * 8}.f32");
        var directory = Path.Combine(input.DirectoryPath, "Caches", "timeline-audio");
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read,
            4096, FileOptions.RandomAccess | FileOptions.DeleteOnClose);
        using (var writer = new BinaryWriter(file, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(.25f);
            writer.Write(-.25f);
            file.Position = (count - 1) * 8;
            writer.Write(-.75f);
            writer.Write(.875f);
        }
        using var source = new TimelineAudioSource(file, directory);
        Assert.Equal(count, source.SampleCount);
        var index = source.BlockCount - 1;
        var timer = Stopwatch.StartNew();
        var tail = await source.ReadAsync(index, false);
        var waveform = timer.Elapsed.TotalMilliseconds;
        timer.Restart();
        var spectrum = await source.ReadAsync(index, true);
        var cold = timer.Elapsed.TotalMilliseconds;
        timer.Restart();
        var warm = await source.ReadAsync(index, true);
        var hot = timer.Elapsed.TotalMilliseconds;
        output.WriteLine($"{count} frames / {source.BlockCount} blocks, tail wave {waveform:F2} ms, " +
            $"spectrum {cold:F2} ms, reload {hot:F2} ms");
        Assert.Equal(count, tail.FirstSample + tail.SampleCount);
        Assert.True(tail.WasBuilt && spectrum.WasBuilt);
        Assert.False(warm.WasBuilt);
        var minimum = float.PositiveInfinity;
        var maximum = float.NegativeInfinity;
        tail.Accumulate(0, long.MaxValue, ref minimum, ref maximum);
        Assert.Equal(-.75f, minimum);
        Assert.Equal(.875f, maximum);
        Assert.True(Column(warm, count - 1).Max() > 0);
        Assert.False(source.HasBlock(0, false));
        Assert.False(source.HasBlock(index - 1, true));
        Assert.Equal(2, Directory.GetFiles(directory, "*.block", SearchOption.AllDirectories).Length);
    }

    [Fact]
    public async Task KeepsTransientAndHaloAcrossBlockBoundaryAndCoarseLevels()
    {
        using var input = new AudioFixture(6, true);
        Write(input, BLOCK, 1, _ => (.875, -.875));
        using var source = await new TimelineAnalysisStore(input.DirectoryPath).OpenAsync(input.Path);
        var right = await source.ReadAsync(1, true);
        var left = await source.ReadAsync(0, true);
        var before = Column(left, BLOCK - HOP);
        var after = Column(right, BLOCK + HOP);
        Assert.True(before.Max() > 0);
        for (var i = 0; i < before.Length; i++)
        {
            Assert.InRange(Math.Abs(before[i] - after[i]), 0, 1);
        }
        Assert.All(Column(left, BLOCK - 4096), value => Assert.Equal(0, value));
        var merged = new byte[TimelineAudioBlock.BINS];
        right.Accumulate(0, long.MaxValue, merged);
        Assert.Equal(Column(right, BLOCK), merged);
        left.Accumulate(0, long.MaxValue, merged);
        Assert.Equal(Column(right, BLOCK), merged);
    }

    [Fact]
    public async Task RebuildsCorruptForeignAndTruncatedBlocksAndReusesOtherLayers()
    {
        using var input = new AudioFixture(.2);
        var store = new TimelineAnalysisStore(input.DirectoryPath);
        using var source = await store.OpenAsync(input.Path);
        var original = await source.ReadAsync(0, true);
        var root = Path.Combine(input.DirectoryPath, "Caches", "timeline-audio", source.Key);
        var path = Assert.Single(Directory.GetFiles(root, "*.block", SearchOption.AllDirectories));
        var bytes = await File.ReadAllBytesAsync(path);
        await source.ReadAsync(0, false);
        using var other = new AudioFixture(.2, true);
        using var otherSource = await store.OpenAsync(other.Path);
        await otherSource.ReadAsync(0, true);
        var otherFile = Assert.Single(Directory.GetFiles(Path.Combine(Path.GetDirectoryName(root)!, otherSource.Key),
            "*.block", SearchOption.AllDirectories));
        foreach (var index in new[] { 0, bytes.Length / 2, bytes.Length - 1, -1, -2, -3 })
        {
            var bad = bytes.ToArray();
            if (index == -3)
            {
                // Retain the original header and substitute a payload with a valid digest from another asset.
                var foreign = await File.ReadAllBytesAsync(otherFile);
                var offset = checked(bytes.Length - (int)original.ByteSize - SHA256.HashSizeInBytes);
                foreign.AsSpan(offset).CopyTo(bad.AsSpan(offset));
            }
            else if (index == -2)
            {
                bad = await File.ReadAllBytesAsync(otherFile);
            }
            else if (index < 0)
            {
                bad = bad[..15];
            }
            else
            {
                bad[index] ^= 1;
            }
            await File.WriteAllBytesAsync(path, bad);
            var recovered = await source.ReadAsync(0, true);
            Assert.True(recovered.WasBuilt);
            Assert.True(original.Data.SequenceEqual(recovered.Data));
            Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
            Assert.False((await source.ReadAsync(0, false)).WasBuilt);
        }
    }

    [Fact]
    public async Task ConcurrentReadersFromDifferentWindowsShareTheWriterAndCancellationAllowsRetry()
    {
        using var input = new AudioFixture(2);
        using var a = await new TimelineAnalysisStore(input.DirectoryPath).OpenAsync(input.Path);
        using var b = await new TimelineAnalysisStore(input.DirectoryPath).OpenAsync(input.Path);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => a.ReadAsync(0, true, cancel.Token));
        Assert.False(a.HasBlock(0, true));
        var blocks = await Task.WhenAll(a.ReadAsync(0, true), b.ReadAsync(0, true), a.ReadAsync(0, true));
        Assert.Single(blocks, block => block.WasBuilt);
        Assert.True(blocks[0].Data.SequenceEqual(blocks[1].Data));
        Assert.True(blocks[0].Data.SequenceEqual(blocks[2].Data));
        var root = Path.Combine(input.DirectoryPath, "Caches", "timeline-audio");
        Assert.Single(Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories));
    }

    private static byte[] Column(TimelineAudioBlock spectrum, long sample)
    {
        var result = new byte[TimelineAudioBlock.BINS];
        spectrum.Accumulate(sample, sample + 1, result);
        return result;
    }

    private static void Write(AudioFixture input, int start, int count, Func<int, (double Left, double Right)> sample)
    {
        using var writer = new BinaryWriter(File.OpenWrite(input.Path));
        writer.BaseStream.Position = 44 + start * 4;
        for (var index = 0; index < count; index++)
        {
            var (left, right) = sample(index);
            writer.Write((short)Math.Round(left * 32768));
            writer.Write((short)Math.Round(right * 32768));
        }
    }
}
