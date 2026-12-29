using System.Text.Json.Nodes;
using NanoVideo.Core.Projects;
using Xunit.Abstractions;

namespace NanoVideo.Media.Tests;

public sealed class BeatAnalysisTests(ITestOutputHelper output) : IDisposable
{
    private const int RATE = AudioMix.SAMPLE_RATE;
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-beat-");
    private string PathName => Path.Combine(root.FullName, "起音脉冲.wav");

    [Theory]
    [InlineData("steady", 126)]
    [InlineData("pickup", 96)]
    [InlineData("ramp", 90)]
    [InlineData("change", 100)]
    [InlineData("gaps", 120)]
    [InlineData("accent", 180)]
    [InlineData("subdivision", 72)]
    [InlineData("fade", 114)]
    [InlineData("rest", 120)]
    public async Task MeasuresOnsetErrorsWithoutLosingTheTempoOctave(string scenario, double bpm)
    {
        var beats = new List<long>();
        var pulses = new List<(long Sample, double Strength)>();
        var seconds = .453;
        if (scenario == "pickup")
        {
            pulses.Add(((long)(.136 * RATE), .2));
        }
        for (var i = 0; i < 24; i++)
        {
            if (scenario == "rest" && i == 12)
            {
                seconds += 8;
            }
            var sample = (long)Math.Round(seconds * RATE);
            beats.Add(sample);
            if (scenario != "gaps" || i is not (4 or 10 or 11 or 18))
            {
                var strength = scenario == "accent" && i % 2 == 1 ? .65 : .9;
                pulses.Add((sample, strength));
            }
            if (scenario == "subdivision" && i < 23)
            {
                pulses.Add((sample + (long)Math.Round(RATE * 30d / bpm), .2));
            }
            var tempo = scenario switch
            {
                "ramp" => bpm + 3 * i,
                "change" when i >= 12 => 160,
                _ => bpm
            };
            seconds += 60 / tempo;
        }
        WritePulses((int)Math.Ceiling(seconds * RATE), pulses, scenario == "fade" ? .04 : .005,
            scenario == "fade" ? RATE / 100 : 0);
        var map = await new BeatAnalysisStore(root.FullName).AnalyzeAsync(PathName);
        Assert.True(map.IsValid);
        var expected = scenario == "rest" ? bpm : 60d * RATE * (beats.Count - 1) / (beats[^1] - beats[0]);
        var estimated = map.Points.Select(time => (long)Math.Round(time * RATE)).ToList();
        var errors = new List<long>();
        foreach (var known in beats)
        {
            var index = estimated.FindIndex(sample => Math.Abs(sample - known) <= RATE / 40);
            if (index >= 0)
            {
                errors.Add(Math.Abs(estimated[index] - known));
                estimated.RemoveAt(index);
            }
        }
        var omitted = beats.Count - errors.Count;
        var halfSpeed = Math.Abs(map.Bpm / expected - .5) < .02;
        output.WriteLine($"{scenario} · BPM={map.Bpm:F3}/{expected:F3}, confidence={map.Confidence:F3}, " +
            $"MAE={errors.DefaultIfEmpty().Average() * 1000 / RATE:F4}ms, max={errors.DefaultIfEmpty().Max()} samples, " +
            $"missed={omitted}, extra={estimated.Count}, halfSpeed={halfSpeed}");
        Assert.Equal(0, omitted);
        Assert.Empty(estimated);
        Assert.False(halfSpeed);
        Assert.InRange(Math.Abs(map.Bpm - expected), 0, .1);
        Assert.InRange(errors.Max(), 0, RATE / 200);
        Assert.True(map.IsReliable);
    }

    [Fact]
    public async Task ResampledImpulsePositionsStayOnTheProjectPcmGrid()
    {
        const int SOURCE_RATE = 44100;
        var pulses = Enumerable.Range(0, 10).Select(i => (Sample: 7297L + i * (SOURCE_RATE / 2), Strength: .8)).ToList();
        WritePulses(5 * SOURCE_RATE, pulses, 0, sampleRate: SOURCE_RATE, pulseSamples: 1);
        var map = await new BeatAnalysisStore(root.FullName).AnalyzeAsync(PathName);
        Assert.True(map.IsReliable);
        Assert.Equal(pulses.Count, map.Points.Length);
        var errors = pulses.Select((pulse, i) => Math.Abs(map.Points[i] - pulse.Sample / (double)SOURCE_RATE) * RATE).ToArray();
        output.WriteLine($"44.1 kHz impulses · BPM={map.Bpm:F3}, mean={errors.Average():F3}, max={errors.Max():F3} samples");
        Assert.InRange(errors.Max(), 0, RATE / 1000d);
        Assert.All(map.Points, t => Assert.Equal(Math.Round(t * RATE), t * RATE, 7));
    }

    [Fact]
    public async Task SilenceNoiseShortAndIrregularPulsesStayUncertain()
    {
        var store = new BeatAnalysisStore(root.FullName);
        WritePulses(2 * RATE, [], 0);
        var empty = await store.AnalyzeAsync(PathName);
        Assert.Empty(empty.Points);
        Assert.Equal(0, empty.Confidence);
        Assert.Equal(0, empty.Bpm);
        WritePulses(8 * RATE, [], .18);
        var noise = await store.AnalyzeAsync(PathName);
        Assert.False(noise.IsReliable);
        WritePulses(2 * RATE, [(2000, .8), (26000, .8)], 0);
        var shortMap = await store.AnalyzeAsync(PathName);
        Assert.False(shortMap.IsReliable);
        var irregular = new[] { .11, .68, 1.01, 1.86, 2.32, 2.93, 3.35, 4.07, 4.92, 5.04, 5.66, 6.51 };
        WritePulses(7 * RATE, irregular.Select(t => ((long)Math.Round(t * RATE), .8)).ToList(), .005);
        var uncertain = await store.AnalyzeAsync(PathName);
        output.WriteLine($"silence={empty.Confidence:F3}, noise={noise.Confidence:F3}, " +
            $"short={shortMap.Confidence:F3}, irregular={uncertain.Confidence:F3}");
        Assert.False(uncertain.IsReliable);
    }

    [Fact]
    public async Task CacheReusesProjectPcmAndInvalidatesOnSourceOptionsVersionAndDamage()
    {
        var store = new BeatAnalysisStore(root.FullName);
        var pulses = Enumerable.Range(0, 12).Select(i => (i * RATE / 2L, .8)).ToList();
        WritePulses(6 * RATE, pulses, 0);
        using var source = await new TimelineAnalysisStore(root.FullName).OpenAsync(PathName);
        var initial = await store.AnalyzeAsync(source, new());
        var directory = Path.Combine(root.FullName, "caches", "beats", source.Key);
        var file = Assert.Single(Directory.GetFiles(directory, "*.json"));
        File.SetLastWriteTimeUtc(file, new DateTime(2020, 2, 3, 0, 0, 0, DateTimeKind.Utc));
        var stamp = File.GetLastWriteTimeUtc(file);
        var copy = Path.Combine(root.FullName, "same.wav");
        File.Copy(PathName, copy);
        Assert.Equal(initial.Points, (await store.AnalyzeAsync(copy)).Points);
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(file));
        Assert.Single(Directory.GetFiles(Path.Combine(root.FullName, "caches", "audio"), "*.f32"));
        var adjusted = initial.Move(2, 1.1);
        Assert.NotEqual(adjusted.Points, (await store.AnalyzeAsync(copy)).Points);
        var options = new BeatAnalysisOptions(110, 130);
        var concurrent = await Task.WhenAll(store.AnalyzeAsync(copy, options), store.AnalyzeAsync(source, options));
        Assert.Equal(initial.Points, concurrent[0].Points);
        Assert.Equal(concurrent[0].Points, concurrent[1].Points);
        Assert.Equal(2, Directory.GetFiles(directory, "*.json").Length);
        var slower = await store.AnalyzeAsync(source, new(55, 65));
        Assert.InRange(slower.Bpm, 59.9, 60.1);
        Assert.False(slower.IsReliable);
        var json = JsonNode.Parse(await File.ReadAllTextAsync(file))!;
        json["Version"] = -1;
        json["Map"]!["Points"]![2] = 1.1;
        await File.WriteAllTextAsync(file, json.ToJsonString());
        Assert.Equal(initial.Points, (await store.AnalyzeAsync(source, new())).Points);
        await File.WriteAllTextAsync(file, "{");
        Assert.Equal(initial.Points, (await store.AnalyzeAsync(copy)).Points);
        WritePulses(6 * RATE, pulses.Select(p => (p.Item1 + 2000, p.Item2)).ToList(), 0);
        var replacement = await store.AnalyzeAsync(PathName);
        Assert.NotEqual(initial.FirstBeatSeconds, replacement.FirstBeatSeconds);
        Assert.Equal(2, Directory.GetDirectories(Path.GetDirectoryName(directory)!).Length);
        Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
        Assert.Empty(Directory.GetFiles(directory, "*.lock"));
        File.Delete(file);
        await using (var locked = new FileStream(file + ".lock", FileMode.CreateNew, FileAccess.ReadWrite,
            FileShare.None, 1, FileOptions.DeleteOnClose))
        {
            using var stop = new CancellationTokenSource();
            var blocked = store.AnalyzeAsync(source, new(), stop.Token);
            Assert.False(blocked.IsCompleted);
            stop.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => blocked);
        }
        Assert.False(File.Exists(file));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.AnalyzeAsync(PathName, new CancellationToken(true)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.AnalyzeAsync(PathName, new BeatAnalysisOptions(140, 80)));
    }

    private void WritePulses(int count, List<(long Sample, double Strength)> pulses, double noise, int attack = 0,
        int sampleRate = RATE, int pulseSamples = RATE / 40)
    {
        using var stream = new BinaryWriter(File.Create(PathName));
        stream.Write("RIFF"u8);
        stream.Write(36 + count * 4);
        stream.Write("WAVEfmt "u8);
        stream.Write(16);
        stream.Write((short)1);
        stream.Write((short)2);
        stream.Write(sampleRate);
        stream.Write(sampleRate * 4);
        stream.Write((short)4);
        stream.Write((short)16);
        stream.Write("data"u8);
        stream.Write(count * 4);
        var random = new Random(42);
        var next = 0;
        for (var i = 0; i < count; i++)
        {
            if (next < pulses.Count && i == pulses[next].Sample)
            {
                next++;
            }
            var value = noise * (2 * random.NextDouble() - 1);
            if (next > 0 && i - pulses[next - 1].Sample < pulseSamples)
            {
                var pulse = pulses[next - 1];
                var elapsed = i - pulse.Sample;
                var transient = elapsed == 0 ? 1 : 2 * random.NextDouble() - 1;
                var envelope = attack == 0 ? 1 : Math.Min(1, elapsed / (double)attack);
                value += transient * pulse.Strength * envelope * Math.Exp(-elapsed / (sampleRate * .008));
            }
            var sample = (short)Math.Round(value * 32767);
            stream.Write(sample);
            stream.Write((short)-sample);
        }
    }

    public void Dispose() => root.Delete(true);
}
