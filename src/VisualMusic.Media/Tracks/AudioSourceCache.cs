using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;

namespace VisualMusic.Media;

/// <summary>以源文件内容和解码配置为键，不同轨道可共享 PCM 并独立管理句柄。</summary>
public sealed class AudioSourceCache(string cacheDirectory)
{
    private readonly string directory = Path.GetFullPath(cacheDirectory);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> pending = new();

    public async Task<AudioSource> LoadAsync(string path, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var absolutePath = Path.GetFullPath(path);
        var lastWrite = File.GetLastWriteTimeUtc(absolutePath);
        await using var input = new FileStream(absolutePath, FileMode.Open, FileAccess.Read, FileShare.Read,
            65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await SHA256.HashDataAsync(input, token).ConfigureAwait(false);
        var key = $"mono-{AudioDecoder.SAMPLE_RATE}-v1-{Convert.ToHexStringLower(hash)}";
        var gate = pending.GetOrAdd(key, static _ => new(1, 1));
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(directory);
            foreach (var file in Directory.EnumerateFiles(directory, $"{key}.*.f32"))
            {
                var length = Path.GetFileNameWithoutExtension(file).AsSpan(key.Length + 1);
                if (long.TryParse(length, NumberStyles.None, CultureInfo.InvariantCulture, out var expected) &&
                    expected > 0 && expected % sizeof(float) == 0 && new FileInfo(file).Length == expected)
                {
                    return Open(file);
                }
            }

            var temporary = Path.Combine(directory, $".{Guid.NewGuid():N}.tmp");
            try
            {
                long bytes;
                await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                    65536, FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    await AudioDecoder.DecodeAsync(absolutePath, stream, token).ConfigureAwait(false);
                    bytes = stream.Length;
                }
                token.ThrowIfCancellationRequested();
                if (lastWrite != File.GetLastWriteTimeUtc(absolutePath))
                {
                    throw new IOException("解码期间音频源文件发生变化，请重新加载。");
                }
                var target = Path.Combine(directory, $"{key}.{bytes.ToString(CultureInfo.InvariantCulture)}.f32");
                File.Move(temporary, target, overwrite: true);
                return Open(target);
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

    private static AudioSource Open(string path) =>
        new(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 4096, FileOptions.RandomAccess));
}
