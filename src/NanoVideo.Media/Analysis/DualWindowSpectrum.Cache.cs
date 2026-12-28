using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Media;

public sealed partial class DualWindowSpectrum
{
    // 改动窗函数、滤波器、归一化规则或存储布局时递增。
    private const int ALGORITHM_VERSION = 2;
    private const int FRAME_BYTES = STRIDE * sizeof(float);
    private const int BLOCK_FRAMES = 512;
    private static readonly ConcurrentDictionary<string, TaskCompletionSource<DualWindowSpectrum?>> pending = new();

    private DualWindowSpectrum(FrameRate frameRate, double duration, float[] values)
    {
        rate = frameRate;
        DurationSeconds = duration;
        FrameCount = values.Length / STRIDE;
        table = values;
    }

    /// <summary>按音频内容、帧率和算法版本复用全曲分析。损坏的频谱在重新分析完成后原子替换。</summary>
    public static Task<DualWindowSpectrum> LoadCachedAsync(string path, FrameRate frameRate, string directory,
        CancellationToken token = default) => LoadCachedAsync(path, frameRate, directory, null, token);

    /// <summary>读取或构建完整频谱，并报告缓存及计算进度。</summary>
    public static Task<DualWindowSpectrum> LoadCachedAsync(string path, FrameRate frameRate, string directory,
        IProgress<SpectrumProgress>? progress, CancellationToken token)
    {
        return Task.Run(() => LoadCachedCoreAsync(path, frameRate, directory, progress, token), token);
    }

    private static async Task<DualWindowSpectrum> LoadCachedCoreAsync(string path, FrameRate frameRate,
        string directory, IProgress<SpectrumProgress>? progress, CancellationToken token)
    {
        progress?.Report(new(SpectrumStage.CheckingCache));
        var source = Path.GetFullPath(path);
        var lastWrite = File.GetLastWriteTimeUtc(source);
        using var file = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read,
            65536, FileOptions.SequentialScan);
        var length = file.Length;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[65536];
        int count;
        while ((count = file.Read(buffer)) != 0)
        {
            token.ThrowIfCancellationRequested();
            hash.AppendData(buffer.AsSpan(0, count));
        }
        var digest = Convert.ToHexStringLower(hash.GetHashAndReset());
        var key = FormattableString.Invariant($"dual-v{ALGORITHM_VERSION}-{frameRate.Numerator}-{frameRate.Denominator}-{digest}");
        var root = Path.GetFullPath(directory);
        Directory.CreateDirectory(root);
        var target = Path.Combine(root, key + ".spectrum");
        var claim = new TaskCompletionSource<DualWindowSpectrum?>(TaskCreationOptions.RunContinuationsAsynchronously);
        while (true)
        {
            var owner = pending.GetOrAdd(target, claim);
            if (owner == claim)
            {
                break;
            }
            // 发起方取消或失败时，仍在等待的调用方可以接手。
            progress?.Report(new(SpectrumStage.Waiting));
            if (await owner.Task.WaitAsync(token).ConfigureAwait(false) is { } shared)
            {
                return shared;
            }
        }

        DualWindowSpectrum? result = null;
        try
        {
            var cached = ReadCache(target, key, frameRate, token);
            var spectrum = cached ?? await LoadCoreAsync(source, frameRate, progress, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (file.Length != length || File.GetLastWriteTimeUtc(source) != lastWrite)
            {
                throw new IOException(LanguageCatalog.Get("MediaAnalysisSourceChanged"));
            }
            if (cached is null)
            {
                progress?.Report(new(SpectrumStage.Saving));
                spectrum.WriteCache(target, key, token);
            }
            result = spectrum;
            return result;
        }
        finally
        {
            pending.TryRemove(target, out _);
            claim.SetResult(result);
        }
    }

    private static DualWindowSpectrum? ReadCache(string path, string key, FrameRate frameRate, CancellationToken token)
    {
        if (!File.Exists(path))
        {
            return null;
        }
        try
        {
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
                65536, FileOptions.SequentialScan);
            var bytes = input.Length - sizeof(double) - SHA256.HashSizeInBytes;
            if (bytes <= 0 || bytes % FRAME_BYTES != 0 || bytes / sizeof(float) > Array.MaxLength)
            {
                return null;
            }
            Span<byte> header = stackalloc byte[sizeof(double)];
            input.ReadExactly(header);
            var duration = BinaryPrimitives.ReadDoubleLittleEndian(header);
            var count = bytes / FRAME_BYTES;
            var frames = duration * frameRate.Numerator / frameRate.Denominator;
            if (!double.IsFinite(duration) || duration <= 0 || frames > Math.BitIncrement((double)count) ||
                frames < count - 1)
            {
                return null;
            }
            var values = new float[bytes / sizeof(float)];
            var checksum = Transfer(input, values, header, key, token);
            Span<byte> expected = stackalloc byte[SHA256.HashSizeInBytes];
            input.ReadExactly(expected);
            return expected.SequenceEqual(checksum) ? new(frameRate, duration, values) : null;
        }
        catch (Exception error) when (error is FileNotFoundException or EndOfStreamException)
        {
            return null;
        }
    }

    private void WriteCache(string path, string key, CancellationToken token)
    {
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, $".{Guid.NewGuid():N}.tmp");
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                       65536, FileOptions.SequentialScan))
            {
                Span<byte> header = stackalloc byte[sizeof(double)];
                BinaryPrimitives.WriteDoubleLittleEndian(header, DurationSeconds);
                output.Write(header);
                output.Write(Transfer(output, table, header, key, token));
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static byte[] Transfer(FileStream file, Span<float> values, ReadOnlySpan<byte> header, string key,
        CancellationToken token)
    {
        // 校验范围包含文件名中的键，不能将另一首歌或另一算法版本的完整缓存直接改名替代。
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.ASCII.GetBytes(key));
        hash.AppendData(header);
        while (!values.IsEmpty)
        {
            token.ThrowIfCancellationRequested();
            var block = values[..Math.Min(values.Length, STRIDE * BLOCK_FRAMES)];
            var bytes = MemoryMarshal.AsBytes(block);
            if (file.CanRead)
            {
                file.ReadExactly(bytes);
            }
            else
            {
                file.Write(bytes);
            }
            hash.AppendData(bytes);
            values = values[block.Length..];
        }
        return hash.GetHashAndReset();
    }
}
