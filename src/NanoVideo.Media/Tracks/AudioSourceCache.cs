using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Media;

/// <summary>Key PCM by source content and decoder settings so tracks share data while owning independent handles.</summary>
public sealed class AudioSourceCache(string cacheDirectory, bool force = false)
{
    private readonly string directory = Path.GetFullPath(cacheDirectory);
    private static readonly ConcurrentDictionary<string, TaskCompletionSource> pending = new();

    public async Task<AudioSource> LoadAsync(string path, CancellationToken token = default, MediaImportSettings? settings = null)
    {
        var (pcm, hash) = await OpenPcmAsync(path, false, null, token, settings, AudioDecoder.SAMPLE_RATE).ConfigureAwait(false);
        return new(pcm, hash);
    }

    internal async Task<FileStream> LoadPcmAsync(string path, bool stereo, CancellationToken token,
        MediaImportSettings? settings = null, int rate = AudioDecoder.SAMPLE_RATE)
    {
        var (pcm, _) = await OpenPcmAsync(path, stereo, null, token, settings, rate).ConfigureAwait(false);
        return pcm;
    }

    internal async Task<FileStream> LoadStereoAsync(string path, string contentHash, CancellationToken token,
        MediaImportSettings? settings = null, int rate = AudioDecoder.SAMPLE_RATE)
    {
        token.ThrowIfCancellationRequested();
        if (contentHash.Length != SHA256.HashSizeInBytes * 2 || !contentHash.All(char.IsAsciiHexDigit))
        {
            throw new ArgumentException(nameof(contentHash));
        }
        CheckDirectory();
        var hash = contentHash.ToLowerInvariant();
        if (!force && Directory.Exists(directory) && TryOpen(CacheKey(true, hash, rate), true, token) is { } cached)
        {
            return cached;
        }
        var (pcm, _) = await OpenPcmAsync(path, true, hash, token, settings, rate).ConfigureAwait(false);
        return pcm;
    }

    private async Task<(FileStream Pcm, string Hash)> OpenPcmAsync(string path, bool stereo, string? expectedHash,
        CancellationToken token, MediaImportSettings? settings, int rate)
    {
        token.ThrowIfCancellationRequested();
        var absolutePath = Path.GetFullPath(path);
        var lastWrite = File.GetLastWriteTimeUtc(absolutePath);
        await using var input = new FileStream(absolutePath, FileMode.Open, FileAccess.Read, FileShare.Read,
            65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var digest = Convert.ToHexStringLower(await SHA256.HashDataAsync(input, token).ConfigureAwait(false));
        var hash = AudioImport.Identity(digest, settings);
        if (expectedHash is not null && expectedHash != hash || lastWrite != File.GetLastWriteTimeUtc(absolutePath))
        {
            throw new IOException(LanguageCatalog.Get("MediaDecodeSourceChanged"));
        }
        var key = CacheKey(stereo, hash, rate);
        var claim = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var targetKey = Path.Combine(directory, key);
        while (pending.GetOrAdd(targetKey, claim) is { } owner && owner != claim)
        {
            await owner.Task.WaitAsync(token).ConfigureAwait(false);
        }
        try
        {
            CheckDirectory();
            Directory.CreateDirectory(directory);
            if (!force && TryOpen(key, stereo, token) is { } cached)
            {
                return (cached, hash);
            }

            var temporary = Path.Combine(directory, $".{Guid.NewGuid():N}.tmp");
            try
            {
                long bytes;
                string checksum;
                await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
                    65536, FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    if (!stereo && settings is { ProcessesAudio: true })
                    {
                        using var source = await LoadStereoAsync(path, hash, token, settings, rate).ConfigureAwait(false);
                        await Task.Run(() => AudioImport.Downmix(source, stream, token), token).ConfigureAwait(false);
                    }
                    else
                    {
                        await AudioImport.DecodeAsync(absolutePath, stream, stereo, rate, settings, token).ConfigureAwait(false);
                    }
                    bytes = stream.Length;
                    stream.Position = 0;
                    checksum = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, token).ConfigureAwait(false));
                }
                token.ThrowIfCancellationRequested();
                if (lastWrite != File.GetLastWriteTimeUtc(absolutePath))
                {
                    throw new IOException(LanguageCatalog.Get("MediaDecodeSourceChanged"));
                }
                var target = Path.Combine(directory, FormattableString.Invariant($"{key}.{bytes}.f32"));
                var stamp = File.GetLastWriteTimeUtc(temporary).Ticks;
                await File.WriteAllTextAsync(temporary + ".digest", FormattableString.Invariant($"{stamp}/{checksum}"), token)
                    .ConfigureAwait(false);
                File.Move(temporary, target, overwrite: true);
                File.Move(temporary + ".digest", target + ".digest", overwrite: true);
                return (Open(target), hash);
            }
            finally
            {
                File.Delete(temporary);
                File.Delete(temporary + ".digest");
            }
        }
        finally
        {
            pending.TryRemove(targetKey, out _);
            claim.SetResult();
        }
    }

    private void CheckDirectory()
    {
        var info = new DirectoryInfo(directory);
        if (info.LinkTarget is not null || info.Parent?.LinkTarget is not null)
        {
            throw new InvalidDataException(LanguageCatalog.Get("ProjectPathSymlink"));
        }
    }

    internal static string Identity(FileStream pcm) =>
        Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(pcm.Name));

    private static string CacheKey(bool stereo, string hash, int rate)
    {
        var layout = stereo ? "stereo" : "mono";
        return FormattableString.Invariant($"{layout}-{rate}-v3-{hash}");
    }

    private FileStream? TryOpen(string key, bool stereo, CancellationToken token)
    {
        var frameSize = stereo ? 2 * sizeof(float) : sizeof(float);
        foreach (var file in Directory.EnumerateFiles(directory, $"{key}.*.f32"))
        {
            var length = Path.GetFileNameWithoutExtension(file).AsSpan(key.Length + 1);
            var info = new FileInfo(file);
            if (long.TryParse(length, NumberStyles.None, CultureInfo.InvariantCulture, out var expected) &&
                expected > 0 && expected % frameSize == 0 && info.LinkTarget is null && info.Length == expected &&
                new FileInfo(file + ".digest") is { Exists: true, LinkTarget: null } metadata)
            {
                var data = File.ReadAllText(metadata.FullName).Split('/');
                if (data is [var stamp, { Length: SHA256.HashSizeInBytes * 2 } digest])
                {
                    if (stamp == info.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture))
                    {
                        return Open(file);
                    }
                    // A changed modification time can indicate a same-length partial overwrite.
                    using var stream = Open(file);
                    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    var buffer = new byte[65536];
                    while (stream.Read(buffer) is > 0 and var count)
                    {
                        token.ThrowIfCancellationRequested();
                        hash.AppendData(buffer, 0, count);
                    }
                    if (Convert.ToHexStringLower(hash.GetHashAndReset()) == digest)
                    {
                        return Open(file);
                    }
                }
            }
        }
        return null;
    }

    private static FileStream Open(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 4096, FileOptions.RandomAccess);
}
