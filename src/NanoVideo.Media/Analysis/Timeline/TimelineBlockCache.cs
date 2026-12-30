using System.Security.Cryptography;
using NanoVideo.Localization;

namespace NanoVideo.Media;

/// <summary>Each block contains its own level index, data and checksum for self-contained random access.</summary>
internal sealed class TimelineBlockCache(string root, string key, long samples)
{
    private const string WAVE_RECIPE = "wave-v1-minmax";
    private const string SPECTRUM_RECIPE = "spectrum-v1-hann8192-2048-1024-20-20000-db96";
    private readonly string directory = Path.Combine(root, key);

    internal bool Contains(int index, bool spectrum) => File.Exists(BlockPath(index, spectrum));

    private string BlockPath(int index, bool spectrum) =>
        Path.Combine(directory, spectrum ? SPECTRUM_RECIPE : WAVE_RECIPE, $"{index:x8}.block");

    internal async Task<TimelineAudioBlock> ReadAsync(TimelineAudioSource source, int index, bool spectrum,
        CancellationToken token)
    {
        var path = BlockPath(index, spectrum);
        var start = (long)index * TimelineAudioSource.BLOCK_SAMPLES;
        var count = (int)Math.Min(TimelineAudioSource.BLOCK_SAMPLES, samples - start);
        var cached = new TimelineAudioBlock(start, count, spectrum, false);
        var header = Header(cached);
        token.ThrowIfCancellationRequested();
        if (TryRead(path, header, cached))
        {
            return cached;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Coordinate writers across processes by data type and block. Waiters cancel independently and recheck published data after acquiring the lock.
        await using var lease = await ClaimAsync(path + ".lock", token).ConfigureAwait(false);
        if (TryRead(path, header, cached))
        {
            return cached;
        }
        var result = new TimelineAudioBlock(start, count, spectrum, true);
        TimelineAudioAnalyzer.Build(source, result, token);
        Publish(path, header, result, cached, token);
        return result;
    }

    private byte[] Header(TimelineAudioBlock block)
    {
        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes);
        writer.Write("NVTA"u8);
        writer.Write(1);
        writer.Write(key);
        writer.Write(block.IsSpectrum ? SPECTRUM_RECIPE : WAVE_RECIPE);
        writer.Write(AudioDecoder.SAMPLE_RATE);
        writer.Write(samples);
        writer.Write(TimelineAudioSource.BLOCK_SAMPLES);
        writer.Write(TimelineAudioBlock.HOP);
        writer.Write(block.IsSpectrum ? TimelineAudioBlock.BINS : 0);
        writer.Write(TimelineAudioBlock.FACTOR);
        writer.Write(block.FirstSample);
        writer.Write(block.SampleCount);
        writer.Write(block.Offsets.Length);
        foreach (var offset in block.Offsets)
        {
            writer.Write(offset);
        }
        writer.Write(block.ByteSize);
        return bytes.ToArray();
    }

    private static async Task<FileStream> ClaimAsync(string path, CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                return new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (IOException error) when ((error.HResult & 0xffff) is 11 or 32 or 33 or 35)
            {
                await Task.Delay(25, token).ConfigureAwait(false);
            }
        }
    }

    private static bool TryRead(string path, ReadOnlySpan<byte> header, TimelineAudioBlock result)
    {
        if (!File.Exists(path))
        {
            return false;
        }
        try
        {
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (input.Length != header.Length + result.ByteSize + SHA256.HashSizeInBytes)
            {
                return false;
            }
            // Compare the expected index byte for byte. Only the expected layout controls allocations and offsets.
            Span<byte> prefix = stackalloc byte[header.Length];
            input.ReadExactly(prefix);
            if (!prefix.SequenceEqual(header))
            {
                return false;
            }
            input.ReadExactly(result.Data);
            Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
            input.ReadExactly(digest);
            return digest.SequenceEqual(Digest(header, result.Data));
        }
        catch (Exception error) when (error is EndOfStreamException or FileNotFoundException)
        {
            return false;
        }
    }

    private static byte[] Digest(ReadOnlySpan<byte> header, ReadOnlySpan<byte> data)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(header);
        hash.AppendData(data);
        return hash.GetHashAndReset();
    }

    private static void Publish(string path, byte[] header, TimelineAudioBlock result,
        TimelineAudioBlock verification, CancellationToken token)
    {
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            token.ThrowIfCancellationRequested();
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                output.Write(header);
                output.Write(result.Data);
                output.Write(Digest(header, result.Data));
            }
            token.ThrowIfCancellationRequested();
            if (!TryRead(temporary, header, verification) || !verification.Data.SequenceEqual(result.Data))
            {
                throw new InvalidDataException(LanguageCatalog.Get("MediaAnalysisCacheIncomplete"));
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
