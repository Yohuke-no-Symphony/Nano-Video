using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using NanoVideo.Localization;

namespace NanoVideo.Media;

/// <summary>Key PCM by source content and decoder settings so tracks share data while owning independent handles.</summary>
public sealed class AudioSourceCache(string cacheDirectory)
{
    private readonly string directory = Path.GetFullPath(cacheDirectory);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> pending = new();

    public async Task<AudioSource> LoadAsync(string path, CancellationToken token = default)
    {
        var (pcm, hash) = await OpenPcmAsync(path, false, null, token).ConfigureAwait(false);
        return new(pcm, hash);
    }

    internal async Task<FileStream> LoadPcmAsync(string path, bool stereo, CancellationToken token)
    {
        var (pcm, _) = await OpenPcmAsync(path, stereo, null, token).ConfigureAwait(false);
        return pcm;
    }

    internal async Task<FileStream> LoadStereoAsync(string path, string contentHash, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (contentHash.Length != SHA256.HashSizeInBytes * 2 || !contentHash.All(char.IsAsciiHexDigit))
        {
            throw new ArgumentException(nameof(contentHash));
        }
        var hash = contentHash.ToLowerInvariant();
        if (Directory.Exists(directory) && TryOpen(CacheKey(true, hash), true) is { } cached)
        {
            return cached;
        }
        var (pcm, _) = await OpenPcmAsync(path, true, hash, token).ConfigureAwait(false);
        return pcm;
    }

    private async Task<(FileStream Pcm, string Hash)> OpenPcmAsync(string path, bool stereo, string? expectedHash,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var absolutePath = Path.GetFullPath(path);
        var lastWrite = File.GetLastWriteTimeUtc(absolutePath);
        await using var input = new FileStream(absolutePath, FileMode.Open, FileAccess.Read, FileShare.Read,
            65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(input, token).ConfigureAwait(false));
        if (expectedHash is not null && expectedHash != hash)
        {
            throw new IOException(LanguageCatalog.Get("MediaDecodeSourceChanged"));
        }
        var key = CacheKey(stereo, hash);
        var gate = pending.GetOrAdd(key, static _ => new(1, 1));
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(directory);
            if (TryOpen(key, stereo) is { } cached)
            {
                return (cached, hash);
            }

            var temporary = Path.Combine(directory, $".{Guid.NewGuid():N}.tmp");
            try
            {
                long bytes;
                await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                    65536, FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    await AudioDecoder.DecodeAsync(absolutePath, stream, token, stereo).ConfigureAwait(false);
                    bytes = stream.Length;
                }
                token.ThrowIfCancellationRequested();
                if (lastWrite != File.GetLastWriteTimeUtc(absolutePath))
                {
                    throw new IOException(LanguageCatalog.Get("MediaDecodeSourceChanged"));
                }
                var target = Path.Combine(directory, $"{key}.{bytes.ToString(CultureInfo.InvariantCulture)}.f32");
                File.Move(temporary, target, overwrite: true);
                return (Open(target), hash);
            }
            finally
            {
                File.Delete(temporary);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    internal static string Identity(FileStream pcm) =>
        Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(pcm.Name));

    private static string CacheKey(bool stereo, string hash)
    {
        var layout = stereo ? "stereo" : "mono";
        return $"{layout}-{AudioDecoder.SAMPLE_RATE}-v2-{hash}";
    }

    private FileStream? TryOpen(string key, bool stereo)
    {
        var frameSize = stereo ? 2 * sizeof(float) : sizeof(float);
        foreach (var file in Directory.EnumerateFiles(directory, $"{key}.*.f32"))
        {
            var length = Path.GetFileNameWithoutExtension(file).AsSpan(key.Length + 1);
            if (long.TryParse(length, NumberStyles.None, CultureInfo.InvariantCulture, out var expected) &&
                expected > 0 && expected % frameSize == 0 && new FileInfo(file).Length == expected)
            {
                return Open(file);
            }
        }
        return null;
    }

    private static FileStream Open(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 4096, FileOptions.RandomAccess);
}
