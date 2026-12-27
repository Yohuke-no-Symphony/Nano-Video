using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using VisualMusic.Core.Frames;
using VisualMusic.Core.Projects;

namespace VisualMusic.Media;

/// <summary>双窗立体声频谱。按原始采样率预分析全曲，任意拖动与顺序播放读取同一帧。</summary>
public sealed partial class DualWindowSpectrum
{
    public const int BANDS = 96;
    internal const int STRIDE = BANDS + 4;
    private const int LONG_WINDOW = 8192;
    private const int SHORT_WINDOW = 2048;
    private const int STEREO_BYTES = sizeof(float) * 2;
    private readonly float[] table;
    private readonly FrameRate rate;

    private DualWindowSpectrum(FileStream source, int sampleRate, FrameRate frameRate, CancellationToken token)
    {
        rate = frameRate;
        var samples = source.Length / STEREO_BYTES;
        DurationSeconds = samples / (double)sampleRate;
        var divisor = (long)sampleRate * rate.Denominator;
        FrameCount = checked((int)(((Int128)samples * rate.Numerator + divisor - 1) / divisor));
        table = new float[checked(FrameCount * STRIDE)];
        var centers = Enumerable.Range(0, BANDS).Select(i => 40 * Math.Pow(15000d / 40, i / (BANDS - 1d))).ToArray();
        var blend = centers.Select(f => Math.Clamp(Math.Log2(f / 165) / 2, 0, 1)).Concat([0d, 1, 1, 1]).ToArray();
        var bass = new SpectrumFilterBank(sampleRate, LONG_WINDOW, centers);
        var treble = new SpectrumFilterBank(sampleRate, SHORT_WINDOW, centers);
        var options = new ParallelOptions { CancellationToken = token };
        Parallel.For(0, FrameCount, options,
            () => (Stereo: new float[LONG_WINDOW * 2], Fft: new Complex[LONG_WINDOW], Power: new double[LONG_WINDOW / 2 + 1]),
            (frame, _, work) =>
            {
                var center = new FrameContext(frame, frameRate).SampleIndex(sampleRate);
                Read(source, samples, center, work.Stereo);
                Span<double> low = stackalloc double[STRIDE];
                Span<double> high = stackalloc double[STRIDE];
                bass.Measure(work.Stereo, work.Fft, work.Power, low);
                treble.Measure(work.Stereo, work.Fft, work.Power, high);
                for (var i = 0; i < STRIDE; i++)
                {
                    var power = low[i] * (1 - blend[i]) + high[i] * blend[i];
                    table[frame * STRIDE + i] = (float)(10 * Math.Log10(Math.Max(power, 1e-16)));
                }
                return work;
            }, _ => { });
        SpectrumEnvelopes.Normalize(table, frameRate, token);
    }

    public int FrameCount { get; }
    public double DurationSeconds { get; }

    public static async Task<DualWindowSpectrum> LoadAsync(string path, FrameRate frameRate, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var source = Path.GetFullPath(path);
        if (!File.Exists(source))
        {
            throw new FileNotFoundException("找不到频谱分析音轨。", source);
        }
        var sampleRate = await SampleRateAsync(source, token).ConfigureAwait(false);
        var temporary = Path.Combine(Path.GetTempPath(), $"VisualMusic-stereo-{Guid.NewGuid():N}.pcm");
        await using var pcm = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read,
            4096, FileOptions.Asynchronous | FileOptions.RandomAccess | FileOptions.DeleteOnClose);
        await AudioDecoder.DecodeAsync(source, pcm, token, stereo: true, sampleRate: sampleRate).ConfigureAwait(false);
        return await Task.Run(() => new DualWindowSpectrum(pcm, sampleRate, frameRate, token), token).ConfigureAwait(false);
    }

    public float[] SpectrumAt(double seconds) => Slice(seconds, 0, BANDS);

    /// <summary>按低频、中频、高频、全频的顺序返回四路包络。</summary>
    public float[] LevelsAt(double seconds) => Slice(seconds, BANDS, 4);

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

    private static void Read(FileStream file, long samples, long center, Span<float> buffer)
    {
        var start = center - LONG_WINDOW / 2;
        var first = Math.Max(0, start);
        var last = Math.Min(samples, start + LONG_WINDOW);
        var skip = (int)(first - start) * 2;
        var count = (int)(last - first) * 2;
        buffer[..skip].Clear();
        buffer[(skip + count)..].Clear();
        var destination = buffer.Slice(skip, count);
        var remaining = MemoryMarshal.AsBytes(destination);
        var offset = first * STEREO_BYTES;
        while (!remaining.IsEmpty)
        {
            var bytes = RandomAccess.Read(file.SafeFileHandle, remaining, offset);
            if (bytes == 0)
            {
                throw new EndOfStreamException("双声道音频缓存不完整。");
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
        using var process = Process.Start(start) ?? throw new IOException("无法启动 ffprobe。");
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
            throw new InvalidDataException($"无法读取音频采样率。{await error.ConfigureAwait(false)}");
        }
        return rate;
    }
}
