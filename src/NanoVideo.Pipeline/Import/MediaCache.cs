using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using NanoVideo.Localization;
using NanoVideo.Application.Projects;

namespace NanoVideo.Pipeline;

// Content and recipe identify a rebuildable artifact. No authored filename becomes part of the cache path.
internal sealed class MediaCache
{
    private static readonly ConcurrentDictionary<string, TaskCompletionSource> pending = new();
    private readonly string source;
    private readonly DateTime modified;
    private readonly long length;
    private readonly string prefix;
    public bool Force { get; private init; }

    private MediaCache(string projectDirectory, FileInfo file, string key)
    {
        source = file.FullName;
        length = file.Length;
        modified = file.LastWriteTimeUtc;
        prefix = Path.Combine(projectDirectory, "caches", "imports", key);
        AssetDisk.CheckPath(projectDirectory, prefix);
    }

    public static async Task<MediaCache> OpenAsync(string directory, string path, string recipe, CancellationToken token,
        bool force = false)
    {
        var file = new FileInfo(path);
        file.Refresh();
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(input, token).ConfigureAwait(false));
        var version = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(recipe)));
        var cache = new MediaCache(directory, file, $"{hash}-{version}") { Force = force };
        cache.CheckSource();
        return cache;
    }

    private void CheckSource()
    {
        var file = new FileInfo(source);
        if (!file.Exists || file.Length != length || file.LastWriteTimeUtc != modified)
        {
            throw new IOException(LanguageCatalog.Get("MediaDecodeSourceChanged"));
        }
    }

    public string PathFor(string part)
    {
        var path = prefix + "." + part;
        if (new FileInfo(path).LinkTarget is not null)
        {
            throw new InvalidDataException(LanguageCatalog.Get("ProjectPathSymlink"));
        }
        return path;
    }

    public async Task<byte[]> ReadAsync(string part, Func<Task<byte[]>> create, CancellationToken token)
    {
        var path = PathFor(part);
        var claim = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        while (pending.GetOrAdd(path, claim) is { } owner && owner != claim)
        {
            await owner.Task.WaitAsync(token).ConfigureAwait(false);
        }
        try
        {
            if (!Force && File.Exists(path))
            {
                try
                {
                    await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                    if (input.Length >= 32 && input.Length - 32 <= Array.MaxLength)
                    {
                        var expected = new byte[32];
                        var data = new byte[input.Length - 32];
                        await input.ReadExactlyAsync(expected, token).ConfigureAwait(false);
                        await input.ReadExactlyAsync(data, token).ConfigureAwait(false);
                        if (expected.AsSpan().SequenceEqual(SHA256.HashData(data)))
                        {
                            CheckSource();
                            return data;
                        }
                    }
                }
                catch (Exception error) when (error is FileNotFoundException or EndOfStreamException)
                {
                    // A concurrent cache cleanup or an incomplete write is a miss.
                }
            }
            var bytes = await create().ConfigureAwait(false);
            await WriteAsync(part, async file =>
            {
                await file.WriteAsync(SHA256.HashData(bytes), token).ConfigureAwait(false);
                await file.WriteAsync(bytes, token).ConfigureAwait(false);
            }, token).ConfigureAwait(false);
            return bytes;
        }
        finally
        {
            pending.TryRemove(path, out _);
            claim.SetResult();
        }
    }

    public async Task WriteAsync(string part, Func<FileStream, Task> write, CancellationToken token)
    {
        var path = PathFor(part);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await write(file).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
            CheckSource();
            File.Move(temporary, path, true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
