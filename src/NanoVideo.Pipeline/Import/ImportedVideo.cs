using System.Security.Cryptography;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;
using NanoVideo.Media;
using SkiaSharp;

namespace NanoVideo.Pipeline;

// An indexed sequence of independent WebP frames retains alpha, variable PTS and the source display transform.
internal sealed class ImportedVideo(string directory, string path, MediaImportSettings settings)
{
    private const int INDEX_ENTRY = sizeof(double) * 2 + sizeof(long) + sizeof(int) + SHA256.HashSizeInBytes;
    private const int FOOTER_SIZE = SHA256.HashSizeInBytes + sizeof(int);
    private readonly SemaphoreSlim gate = new(1, 1);
    private ProxyFrame[]? frames;
    private string? proxyPath;

    private static Task<MediaCache> CacheAsync(string directory, string path, MediaImportSettings settings, CancellationToken token,
        bool force = false)
    {
        var recipe = FormattableString.Invariant($"proxy-v1-{settings.ProxySize}-{settings.ProxyQuality}");
        return MediaCache.OpenAsync(directory, path, recipe, token, force);
    }

    internal static async Task PrepareAsync(string directory, VideoSource video, string path, MediaImportSettings settings,
        CancellationToken token, bool force = false)
    {
        var cache = await CacheAsync(directory, path, settings, token, force).ConfigureAwait(false);
        _ = await ThumbnailAsync(cache, video, token).ConfigureAwait(false);
        if (settings.VideoProxy)
        {
            _ = await PrepareProxyAsync(cache, video, settings, token).ConfigureAwait(false);
        }
    }

    internal static async Task<byte[]> ThumbnailAsync(string directory, string path, MediaImportSettings settings,
        HardwareMode mode, CancellationToken token)
    {
        var cache = await CacheAsync(directory, path, settings, token).ConfigureAwait(false);
        using var video = await VideoSource.OpenAsync(path, token, mode: mode).ConfigureAwait(false);
        return await ThumbnailAsync(cache, video, token).ConfigureAwait(false);
    }

    private static Task<byte[]> ThumbnailAsync(MediaCache cache, VideoSource video, CancellationToken token) =>
        cache.ReadAsync("poster", async () =>
        {
            var frame = await video.GetFrameAsync(Math.Min(video.DurationSeconds * .1, 1), token).ConfigureAwait(false);
            var factor = Math.Min(1d, 256d / Math.Max(video.Width, video.Height));
            return Encode(frame, factor, SKEncodedImageFormat.Png, 100);
        }, token);

    private static async Task<ProxyFrame[]> PrepareProxyAsync(MediaCache cache, VideoSource video,
        MediaImportSettings settings, CancellationToken token)
    {
        var path = cache.PathFor("proxy");
        if (!cache.Force && TryReadIndex(path, video.DurationSeconds) is { } ready)
        {
            return ready;
        }
        var factor = Math.Min(1d, (double)settings.ProxySize / Math.Min(video.Width, video.Height));
        var result = new List<ProxyFrame>();
        await cache.WriteAsync("proxy", async file =>
        {
            var time = 0d;
            while (time < video.DurationSeconds)
            {
                token.ThrowIfCancellationRequested();
                var (lease, end) = await video.AcquireWindowAsync(time, token).ConfigureAwait(false);
                byte[] encoded;
                try
                {
                    encoded = Encode(lease.Frame, factor, SKEncodedImageFormat.Webp, settings.ProxyQuality);
                }
                finally
                {
                    lease.Release();
                }
                end = Math.Min(video.DurationSeconds, end);
                if (end <= time)
                {
                    throw new InvalidDataException(LanguageCatalog.Get("MediaNoFrames"));
                }
                result.Add(new(time, end, file.Position, encoded.Length, SHA256.HashData(encoded)));
                await file.WriteAsync(encoded, token).ConfigureAwait(false);
                time = end;
            }
            using var index = new MemoryStream();
            using var writer = new BinaryWriter(index);
            foreach (var entry in result)
            {
                writer.Write(entry.Start);
                writer.Write(entry.End);
                writer.Write(entry.Offset);
                writer.Write(entry.Length);
                writer.Write(entry.Digest);
            }
            writer.Flush();
            var bytes = index.ToArray();
            await file.WriteAsync(bytes, token).ConfigureAwait(false);
            await file.WriteAsync(SHA256.HashData(bytes), token).ConfigureAwait(false);
            await file.WriteAsync(BitConverter.GetBytes(result.Count), token).ConfigureAwait(false);
        }, token).ConfigureAwait(false);
        return [.. result];
    }

    private static ProxyFrame[]? TryReadIndex(string path, double duration)
    {
        if (!File.Exists(path))
        {
            return null;
        }
        try
        {
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (input.Length < FOOTER_SIZE)
            {
                return null;
            }
            input.Position = input.Length - FOOTER_SIZE;
            using var reader = new BinaryReader(input);
            var hash = reader.ReadBytes(SHA256.HashSizeInBytes);
            var count = reader.ReadInt32();
            var size = (long)count * INDEX_ENTRY;
            var start = input.Length - FOOTER_SIZE - size;
            if (count <= 0 || size > Array.MaxLength || start < count)
            {
                return null;
            }
            input.Position = start;
            var data = reader.ReadBytes((int)size);
            if (!hash.AsSpan().SequenceEqual(SHA256.HashData(data)))
            {
                return null;
            }
            using var index = new BinaryReader(new MemoryStream(data));
            var entries = new ProxyFrame[count];
            var next = 0d;
            long offset = 0;
            for (var i = 0; i < count; i++)
            {
                var entry = new ProxyFrame(index.ReadDouble(), index.ReadDouble(), index.ReadInt64(), index.ReadInt32(),
                    index.ReadBytes(SHA256.HashSizeInBytes));
                if (entry.Start != next || !double.IsFinite(entry.End) || entry.End <= next ||
                    entry.Offset != offset || entry.Length <= 0 || entry.Length > start - offset)
                {
                    return null;
                }
                entries[i] = entry;
                next = entry.End;
                offset += entry.Length;
            }
            return offset == start && next == duration ? entries : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    internal async Task<VideoFrameWindow?> ReadAsync(VideoSource video, double seconds, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (frames is null)
            {
                if (proxyPath is null)
                {
                    var cache = await CacheAsync(directory, path, settings, token).ConfigureAwait(false);
                    proxyPath = cache.PathFor("proxy");
                }
                frames = TryReadIndex(proxyPath, video.DurationSeconds);
                if (frames is null)
                {
                    return null;
                }
            }
            var index = Array.BinarySearch(frames, new ProxyFrame(seconds + VideoSource.PTS_ROUNDING_SECONDS, 0, 0, 0, []),
                Comparer<ProxyFrame>.Create((a, b) => a.Start.CompareTo(b.Start)));
            var entry = frames[Math.Max(0, index < 0 ? ~index - 1 : index)];
            await using var file = new FileStream(proxyPath!, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
                4096, FileOptions.Asynchronous | FileOptions.RandomAccess);
            file.Position = entry.Offset;
            var data = new byte[entry.Length];
            await file.ReadExactlyAsync(data, token).ConfigureAwait(false);
            if (entry.Digest.AsSpan().SequenceEqual(SHA256.HashData(data)))
            {
                using var bitmap = SKImage.FromEncodedData(data);
                if (bitmap is not null)
                {
                    using var raw = new SKBitmap(bitmap.Width, bitmap.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
                    if (bitmap.ReadPixels(raw.Info, raw.GetPixels(), raw.RowBytes, 0, 0))
                    {
                        return new(new(raw.Width, raw.Height, entry.Start, raw.Bytes), entry.End);
                    }
                }
            }
            frames = null;
            File.Delete(proxyPath!);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            // The caller falls back to the exact source for this interval.
            frames = null;
        }
        finally
        {
            gate.Release();
        }
        return null;
    }

    private static byte[] Encode(VideoFrame frame, double scale, SKEncodedImageFormat format, int quality)
    {
        var width = Math.Max(1, (int)Math.Round(frame.Width * scale));
        var height = Math.Max(1, (int)Math.Round(frame.Height * scale));
        using var source = SKImage.FromPixelCopy(new(frame.Width, frame.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul),
            frame.Bgra);
        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        surface.Canvas.Clear(SKColors.Transparent);
        surface.Canvas.DrawImage(source, SKRect.Create(width, height), new SKSamplingOptions(SKFilterMode.Linear));
        using var image = surface.Snapshot();
        using var data = image.Encode(format, quality) ?? throw new InvalidDataException(LanguageCatalog.Get("MediaNoFrames"));
        return data.ToArray();
    }
}
