using System.Buffers;
using NanoVideo.Core.Projects;
using NanoVideo.Media;

namespace NanoVideo.Pipeline;

internal sealed class MusicAudio
{
    private const int HOP = TimelineAudioBlock.HOP;
    private const int BINS = TimelineAudioBlock.BINS;
    private const int MAX_SPECTRUM_WORKERS = 4;
    private const int BLOCK = TimelineAudioSource.BLOCK_SAMPLES;
    private static readonly double[] frequencies = Enumerable.Range(0, BINS).Select(TimelineAudioBlock.Frequency).ToArray();
    private static readonly double[] amplitudes = Enumerable.Range(0, 256)
        .Select(value => value == 0 ? 0 : Math.Pow(10, (value / 255d - 1) * 96 / 20)).ToArray();
    private readonly Dictionary<(MusicOutput Output, int Low, int High), float[][]> features = [];
    private readonly long sampleCount;

    private MusicAudio(long sampleCount)
    {
        this.sampleCount = sampleCount;
    }

    internal static async Task<MusicAudio> ReadAsync(TimelineAudioSource pcm, Guid assetId, double offset,
        MusicBinding[] bindings, CancellationToken token, bool parallelSpectrum)
    {
        var audio = new MusicAudio(pcm.SampleCount);
        var blocks = new bool[pcm.BlockCount];
        foreach (var binding in bindings)
        {
            foreach (var request in binding.Requests.Where(request => request.NeedsAudio))
            {
                var key = Key(request.Output, binding.Controller);
                if (!audio.features.ContainsKey(key))
                {
                    audio.features.Add(key, new float[pcm.BlockCount][]);
                }
            }
            if (binding.Controller.AssetId.HasValue)
            {
                Array.Fill(blocks, true);
                continue;
            }
            var history = binding.Requests.Any(request => request.NeedsAudio && (request.Attack > 0 || request.Release > 0));
            foreach (var clip in binding.Clips.Where(clip => clip.AssetId == assetId))
            {
                var first = history ? 0 : BlockAt(clip.SourceIn - offset, pcm.BlockCount);
                var end = BlockAt(clip.SourceTime(clip.End) - offset, pcm.BlockCount);
                if (first < pcm.BlockCount && end >= first)
                {
                    Array.Fill(blocks, true, first, Math.Min(pcm.BlockCount - first, end - first + 1));
                }
            }
        }
        await Task.Run(() => audio.FillAsync(pcm, blocks, token, parallelSpectrum), token).ConfigureAwait(false);
        return audio;
    }

    private static int BlockAt(double seconds, int count) =>
        (int)Math.Clamp(seconds * AudioMix.SAMPLE_RATE / BLOCK, 0, count);

    private static (MusicOutput Output, int Low, int High) Key(MusicOutput output, MusicController controller)
    {
        if (output is not (MusicOutput.BandPeak or MusicOutput.BandRms))
        {
            return (output == MusicOutput.Rms ? MusicOutput.Energy : output, 0, 0);
        }
        if (controller.HighHz < frequencies[0] || controller.LowHz > frequencies[^1])
        {
            return (output, BINS, BINS + 1);
        }
        var low = Array.BinarySearch(frequencies, controller.LowHz);
        var high = Array.BinarySearch(frequencies, controller.HighHz);
        low = low < 0 ? ~low : low;
        high = high < 0 ? ~high : high + 1;
        return (output, low, Math.Max(low + 1, high));
    }

    internal Func<double, double> Reader(MusicOutput output, MusicController controller)
    {
        var table = features[Key(output, controller)];
        return seconds =>
        {
            var sample = (long)Math.Floor(Math.BitIncrement(seconds * AudioMix.SAMPLE_RATE));
            if (sample < 0 || sample >= sampleCount)
            {
                return 0;
            }
            var value = table[sample / BLOCK]?[(sample % BLOCK) / HOP] ?? 0;
            return output == MusicOutput.Rms ? Math.Sqrt(value) : value;
        };
    }

    private async Task FillAsync(TimelineAudioSource pcm, bool[] blocks, CancellationToken token, bool parallelSpectrum)
    {
        var energy = features.GetValueOrDefault((MusicOutput.Energy, 0, 0));
        var peak = features.GetValueOrDefault((MusicOutput.Peak, 0, 0));
        var bands = features.Where(feature => feature.Key.Output is MusicOutput.BandPeak or MusicOutput.BandRms)
            .ToArray();
        // Blocks use independent FFT state and disjoint feature columns. Bound scratch storage and
        // leave room for concurrent rig binding. Envelope smoothing still runs in source order afterwards.
        var indices = Enumerable.Range(0, blocks.Length).Where(index => blocks[index]);
        if (parallelSpectrum && bands.Length != 0 && Environment.ProcessorCount > 2)
        {
            var options = new ParallelOptions
            {
                CancellationToken = token,
                MaxDegreeOfParallelism = Math.Min(MAX_SPECTRUM_WORKERS, Environment.ProcessorCount / 2)
            };
            await Parallel.ForEachAsync(indices, options, FillBlockAsync).ConfigureAwait(false);
            return;
        }
        foreach (var index in indices)
        {
            await FillBlockAsync(index, token).ConfigureAwait(false);
        }

        async ValueTask FillBlockAsync(int index, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            var start = (long)index * BLOCK;
            var frames = (int)Math.Min(BLOCK, sampleCount - start);
            var columns = (frames + HOP - 1) / HOP;
            foreach (var table in features.Values)
            {
                table[index] = new float[columns];
            }
            if (peak is not null || energy is not null)
            {
                var samples = ArrayPool<float>.Shared.Rent(frames * 2);
                try
                {
                    pcm.ReadSamples(start, samples.AsSpan(0, frames * 2));
                    Waveform(samples.AsSpan(0, frames * 2), energy?[index], peak?[index]);
                }
                finally
                {
                    ArrayPool<float>.Shared.Return(samples);
                }
            }
            if (bands.Length > 0)
            {
                var spectrum = await pcm.ReadAsync(index, true, cancellation).ConfigureAwait(false);
                Bands(spectrum, bands, index, columns);
            }
        }
    }

    private static void Waveform(ReadOnlySpan<float> samples, float[]? energy, float[]? peak)
    {
        for (var first = 0; first < samples.Length; first += HOP * 2)
        {
            var window = samples.Slice(first, Math.Min(samples.Length - first, HOP * 2));
            var sum = 0d;
            var maximum = 0f;
            foreach (var sample in window)
            {
                sum += sample * (double)sample;
                maximum = Math.Max(maximum, Math.Abs(sample));
            }
            var column = first / (HOP * 2);
            if (energy != null)
            {
                energy[column] = (float)(sum / window.Length);
            }
            if (peak != null)
            {
                peak[column] = maximum;
            }
        }
    }

    private static void Bands(TimelineAudioBlock spectrum,
        KeyValuePair<(MusicOutput Output, int Low, int High), float[][]>[] bands, int block, int columns)
    {
        Span<byte> bins = stackalloc byte[BINS];
        for (var column = 0; column < columns; column++)
        {
            var first = spectrum.FirstSample + column * HOP;
            bins.Clear();
            spectrum.Accumulate(first, first + HOP, bins);
            foreach (var (key, table) in bands)
            {
                var sum = 0d;
                var peak = 0d;
                for (var i = key.Low; i < key.High && i < BINS; i++)
                {
                    var value = amplitudes[bins[i]];
                    sum += value * value;
                    peak = Math.Max(peak, value);
                }
                table[block][column] = (float)(key.Output == MusicOutput.BandRms
                    ? Math.Sqrt(sum / (key.High - key.Low)) : peak);
            }
        }
    }
}
