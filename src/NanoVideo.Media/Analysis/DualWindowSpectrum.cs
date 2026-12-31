using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using NanoVideo.Core.Frames;
using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Media;

/// <summary>Dual-window stereo spectrum computed at source rate. Seeking and sequential playback read the same frames.</summary>
public sealed partial class DualWindowSpectrum
{
    public const int BANDS = 96;
    internal const int STRIDE = BANDS + 4;
    private const int LONG_WINDOW = 8192;
    private const int SHORT_WINDOW = 2048;
    private const int STEREO_BYTES = sizeof(float) * 2;
    private const int MAX_BLOCK_SAMPLES = 65536;
    private const int MAX_BLOCK_FRAMES = 128;
    private readonly float[] table;
    private readonly FrameRate rate;

    private DualWindowSpectrum(FileStream source, int sampleRate, FrameRate frameRate,
        IProgress<SpectrumProgress>? progress, CancellationToken token)
    {
        rate = frameRate;
        var samples = source.Length / STEREO_BYTES;
        DurationSeconds = samples / (double)sampleRate;
        var divisor = (long)sampleRate * rate.Denominator;
        FrameCount = checked((int)(((Int128)samples * rate.Numerator + divisor - 1) / divisor));
        table = new float[checked(FrameCount * STRIDE)];
        var centers = Enumerable.Range(0, BANDS).Select(i => 40 * Math.Pow(15000d / 40, i / (BANDS - 1d))).ToArray();
        var blend = centers.Select(f => Math.Clamp(Math.Log2(f / 165) / 2, 0, 1)).Concat([0d, 1, 1, 1]).ToArray();
        using var bass = new SpectrumFilterBank(sampleRate, LONG_WINDOW, centers);
        using var treble = new SpectrumFilterBank(sampleRate, SHORT_WINDOW, centers);
        var options = new ParallelOptions
        {
            CancellationToken = token, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1)
        };
        var handle = source.SafeFileHandle;
        var blockFrames = (int)Math.Clamp((long)MAX_BLOCK_SAMPLES * rate.Numerator / divisor, 1, MAX_BLOCK_FRAMES);
        var blockSamples = LONG_WINDOW + (int)Center(blockFrames - 1) + 1;
        var completed = 0;
        var progressLock = new Lock();
        progress?.Report(new(SpectrumStage.Transforming, 0, FrameCount));
        Parallel.For(0, (FrameCount + blockFrames - 1) / blockFrames, options,
            () => (Stereo: new float[blockSamples * 2], Real: new double[LONG_WINDOW],
                Imaginary: new double[LONG_WINDOW], Power: new double[LONG_WINDOW / 2 + 1]),
            (block, _, work) =>
            {
                var first = block * blockFrames;
                var end = Math.Min(FrameCount, first + blockFrames);
                var origin = Center(first);
                var length = LONG_WINDOW + (int)(Center(end - 1) - origin);
                Read(handle, samples, origin, work.Stereo.AsSpan(0, length * 2));
                Span<double> low = stackalloc double[STRIDE];
                Span<double> high = stackalloc double[STRIDE];
                for (var frame = first; frame < end; frame++)
                {
                    token.ThrowIfCancellationRequested();
                    var stereo = work.Stereo.AsSpan((int)(Center(frame) - origin) * 2, LONG_WINDOW * 2);
                    bass.Measure(stereo, work.Real, work.Imaginary, work.Power, low);
                    treble.Measure(stereo, work.Real, work.Imaginary, work.Power, high);
                    for (var i = 0; i < STRIDE; i++)
                    {
                        var power = low[i] * (1 - blend[i]) + high[i] * blend[i];
                        table[frame * STRIDE + i] = (float)(10 * Math.Log10(Math.Max(power, 1e-16)));
                    }
                }
                ReportBlock(end - first);
                return work;
            }, _ => { });
        token.ThrowIfCancellationRequested();
        progress?.Report(new(SpectrumStage.Normalizing));
        SpectrumEnvelopes.Normalize(table, frameRate, options);

        long Center(int frame) => new FrameContext(frame, frameRate).SampleIndex(sampleRate);

        void ReportBlock(int count)
        {
            if (progress is null)
            {
                return;
            }
            lock (progressLock)
            {
                var previous = completed;
                completed += count;
                if (completed * 100L / FrameCount != previous * 100L / FrameCount)
                {
                    progress.Report(new(SpectrumStage.Transforming, completed, FrameCount));
                }
            }
        }
    }

    public int FrameCount { get; }
    public VideoTime DurationSeconds { get; }

    /// <summary>Analyze the whole stereo track at its source sample rate with one reference level across bands.</summary>
    public static Task<DualWindowSpectrum> LoadAsync(string path, FrameRate frameRate, CancellationToken token = default) =>
        LoadCoreAsync(path, frameRate, null, token);

    /// <summary>Analyze overlapping inputs on the mixed timeline channels with the same dual windows and normalization.</summary>
    public static async Task<DualWindowSpectrum> FromMixAsync(AudioMix mix, VideoTime start, VideoTime duration,
        FrameRate frameRate, IProgress<SpectrumProgress>? progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        progress?.Report(new(SpectrumStage.Decoding));
        var temporary = Path.Combine(Path.GetTempPath(), $"NanoVideo-mix-{Guid.NewGuid():N}.pcm");
        await using var pcm = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read,
            4096, FileOptions.Asynchronous | FileOptions.RandomAccess | FileOptions.DeleteOnClose);
        await mix.WriteAsync(pcm, start, Math.Max(1d / AudioMix.SAMPLE_RATE, duration), token).ConfigureAwait(false);
        await pcm.FlushAsync(token).ConfigureAwait(false);
        return await Task.Run(() => new DualWindowSpectrum(pcm, AudioMix.SAMPLE_RATE, frameRate, progress, token), token)
            .ConfigureAwait(false);
    }

    private static async Task<DualWindowSpectrum> LoadCoreAsync(string path, FrameRate frameRate,
        IProgress<SpectrumProgress>? progress, CancellationToken token, MediaImportSettings? settings = null,
        AudioSourceCache? cache = null, string? digest = null)
    {
        token.ThrowIfCancellationRequested();
        var source = Path.GetFullPath(path);
        if (!File.Exists(source))
        {
            throw new FileNotFoundException(LanguageCatalog.Get("MediaSpectrumTrackMissing"), source);
        }
        progress?.Report(new(SpectrumStage.Decoding));
        var sampleRate = await SampleRateAsync(source, token).ConfigureAwait(false);
        if (cache is not null && digest is not null)
        {
            using var cached = await cache.LoadStereoAsync(path, digest, token, settings, sampleRate).ConfigureAwait(false);
            return await Task.Run(() => new DualWindowSpectrum(cached, sampleRate, frameRate, progress, token), token)
                .ConfigureAwait(false);
        }
        var temporary = Path.Combine(Path.GetTempPath(), $"NanoVideo-stereo-{Guid.NewGuid():N}.pcm");
        await using var pcm = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read,
            4096, FileOptions.Asynchronous | FileOptions.RandomAccess | FileOptions.DeleteOnClose);
        await AudioImport.DecodeAsync(source, pcm, true, sampleRate, settings, token).ConfigureAwait(false);
        return await Task.Run(() => new DualWindowSpectrum(pcm, sampleRate, frameRate, progress, token), token)
            .ConfigureAwait(false);
    }

    public float[] SpectrumAt(VideoTime seconds) => Slice(seconds, 0, BANDS);

    /// <summary>Return envelopes for bass, midrange, treble and the full band, in that order.</summary>
    public float[] LevelsAt(VideoTime seconds) => Slice(seconds, BANDS, 4);

    private float[] Slice(double seconds, int first, int count)
    {
        if (!double.IsFinite(seconds))
        {
            throw new ArgumentOutOfRangeException(nameof(seconds));
        }
        if (seconds < 0 || seconds >= DurationSeconds)
        {
            return new float[count];
        }
        var value = seconds * rate.Numerator / rate.Denominator;
        var index = Math.Min(FrameCount - 1, (int)Math.Floor(Math.BitIncrement(value)));
        return table.AsSpan(index * STRIDE + first, count).ToArray();
    }

    private static void Read(SafeFileHandle file, long samples, long center, Span<float> buffer)
    {
        var start = center - LONG_WINDOW / 2;
        var first = Math.Max(0, start);
        var last = Math.Min(samples, start + buffer.Length / 2);
        var skip = (int)(first - start) * 2;
        var count = (int)(last - first) * 2;
        buffer[..skip].Clear();
        buffer[(skip + count)..].Clear();
        var destination = buffer.Slice(skip, count);
        var remaining = MemoryMarshal.AsBytes(destination);
        var offset = first * STEREO_BYTES;
        while (!remaining.IsEmpty)
        {
            var bytes = RandomAccess.Read(file, remaining, offset);
            if (bytes == 0)
            {
                throw new EndOfStreamException(LanguageCatalog.Get("MediaStereoCacheIncomplete"));
            }
            remaining = remaining[bytes..];
            offset += bytes;
        }
        foreach (ref var sample in destination)
        {
            if (!float.IsFinite(sample))
            {
                sample = 0;
            }
        }
    }

    private static async Task<int> SampleRateAsync(string source, CancellationToken token)
    {
        var start = new ProcessStartInfo(MediaTools.Resolve("ffprobe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            ArgumentList =
            {
                "-v", "error", "-select_streams", "a:0", "-show_entries", "stream=sample_rate",
                "-of", "default=noprint_wrappers=1:nokey=1", source
            }
        };
        using var process = Process.Start(start)
            ?? throw new IOException(LanguageCatalog.Format("MediaToolStartFailed", "ffprobe"));
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync(token).ConfigureAwait(false);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill();
                await process.WaitForExitAsync().ConfigureAwait(false);
            }
            await Task.WhenAll(output, error).ConfigureAwait(false);
        }
        if (process.ExitCode != 0 || !int.TryParse(await output.ConfigureAwait(false), out var rate) || rate <= 0)
        {
            var detail = await error.ConfigureAwait(false);
            throw new InvalidDataException(LanguageCatalog.Format("MediaSampleRateReadFailed", detail));
        }
        return rate;
    }
}
