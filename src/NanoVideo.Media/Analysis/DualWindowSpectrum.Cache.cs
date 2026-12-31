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
    // Increment when the window, filter, normalization or storage layout changes.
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

    /// <summary>Reuse analysis by audio content, frame rate and algorithm version. Atomically replace corrupt spectra after recomputation.</summary>
    public static Task<DualWindowSpectrum> LoadCachedAsync(string path, FrameRate frameRate, string directory,
        CancellationToken token = default) => LoadCachedAsync(path, frameRate, directory, null, token);

    /// <summary>Read or build the complete spectrum and report cache and computation progress.</summary>
    public static Task<DualWindowSpectrum> LoadCachedAsync(string path, FrameRate frameRate, string directory,
        IProgress<SpectrumProgress>? progress, CancellationToken token, MediaImportSettings? settings = null,
        AudioSourceCache? audioCache = null)
    {
        return Task.Run(() => LoadCachedCoreAsync(path, frameRate, directory, progress, token, settings, audioCache), token);
    }

    private static async Task<DualWindowSpectrum> LoadCachedCoreAsync(string path, FrameRate frameRate,
        string directory, IProgress<SpectrumProgress>? progress, CancellationToken token,
        MediaImportSettings? settings, AudioSourceCache? audioCache)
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
        var digest = AudioImport.Identity(Convert.ToHexStringLower(hash.GetHashAndReset()), settings);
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
            // Another waiting caller can take over if the initiator cancels or fails.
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
            var spectrum = cached ?? await LoadCoreAsync(source, frameRate, progress, token, settings, audioCache, digest).ConfigureAwait(false);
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
        // Include the filename key in validation so renaming a cache cannot substitute another track or algorithm version.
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
