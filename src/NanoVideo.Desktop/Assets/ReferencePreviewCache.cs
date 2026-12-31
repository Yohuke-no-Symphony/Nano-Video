using NanoVideo.Core.Projects;
using NanoVideo.Media;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Assets;

internal sealed class ReferencePreviewCache
{
    private const int BUDGET_BYTES = 16 * 1024 * 1024;
    private readonly SemaphoreSlim decoder = new(1, 1);
    private readonly SemaphoreSlim waveforms = new(1, 1);
    private readonly SemaphoreSlim materials = new(1, 1);
    private readonly SemaphoreSlim text = new(1, 1);
    private readonly Dictionary<(string Version, int Size), byte[]> cache = [];
    private readonly Queue<(string Version, int Size)> order = [];
    private int bytes;

    internal Task<byte[]> ReadMediaAsync(string path, ProjectAsset asset, HardwareMode decode, int size, CancellationToken token,
        string? projectDirectory = null) =>
        asset.Kind == AssetKind.Audio
            ? ReadCoreAsync(waveforms, "audio|" + MediaVersion(path, asset, HardwareMode.Cpu), size,
                () => AudioThumbnail.RenderAsync(path, size, token, projectDirectory, asset.ImportSettings), token)
            : ReadCoreAsync(decoder, "media|" + MediaVersion(path, asset, decode), size,
                () => projectDirectory is null ? MediaAsync(path, asset.Kind == AssetKind.Video, decode, size, token) :
                    CachedThumbnailAsync(projectDirectory, path, asset, decode, size, token), token);

    private static async Task<byte[]> CachedThumbnailAsync(string directory, string path, ProjectAsset asset,
        HardwareMode decode, int size, CancellationToken token)
    {
        var data = asset.Kind == AssetKind.Image
            ? await ImportedImage.ReadThumbnailAsync(directory, path, asset.ImportSettings ?? new(), size, token).ConfigureAwait(false)
            : await ImportedVideo.ThumbnailAsync(directory, path, asset.ImportSettings ?? new(), decode, token).ConfigureAwait(false);
        using var image = SKImage.FromEncodedData(data) ?? throw new InvalidDataException(path);
        return Scale(image, size);
    }

    internal static string MediaVersion(string path, ProjectAsset asset, HardwareMode decode) =>
        $"{Version(path)}|{asset.Kind}|{asset.Fingerprint}|{asset.ImportSettings}|{decode}";

    internal Task<byte[]> ReadAsync(string version, int size, Func<Task<byte[]>> render, CancellationToken token) =>
        ReadCoreAsync(materials, "material|" + version, size, render, token);

    internal Task<byte[]> ReadTextAsync(string version, int size, Func<byte[]> render, CancellationToken token) =>
        ReadCoreAsync(text, "text|" + version, size, () => Task.FromResult(render()), token);

    private async Task<byte[]> ReadCoreAsync(SemaphoreSlim queue, string version, int size, Func<Task<byte[]>> render,
        CancellationToken token)
    {
        // Material rendering can request a video poster. All queues share the same byte budget,
        // but waiting for the decoder must never require re-entering the material queue.
        await queue.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var key = (version, size);
            lock (cache)
            {
                if (cache.TryGetValue(key, out var cached))
                {
                    return cached;
                }
            }
            var thumbnail = await render().ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (thumbnail.Length <= BUDGET_BYTES)
            {
                lock (cache)
                {
                    while (bytes + thumbnail.Length > BUDGET_BYTES && order.TryDequeue(out var previous))
                    {
                        bytes -= cache[previous].Length;
                        cache.Remove(previous);
                    }
                    bytes += thumbnail.Length;
                    cache.Add(key, thumbnail);
                    order.Enqueue(key);
                }
            }
            return thumbnail;
        }
        finally
        {
            queue.Release();
        }
    }

    internal static string Version(string path)
    {
        var file = new FileInfo(path);
        return $"{path}|{file.LastWriteTimeUtc.Ticks}|{file.Length}";
    }

    internal static async Task<byte[]> MediaAsync(string path, bool video, HardwareMode decode, int size, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!video)
        {
            using var input = SKImage.FromEncodedData(path) ?? throw new InvalidDataException(path);
            return Scale(input, size);
        }

        using var movie = await VideoSource.OpenAsync(path, token, 0, decode).ConfigureAwait(false);
        var frame = await movie.GetFrameAsync(Math.Clamp(movie.DurationSeconds * .1, 0, 1), token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        using var image = SKImage.FromPixelCopy(new SKImageInfo(frame.Width, frame.Height, SKColorType.Bgra8888,
            SKAlphaType.Unpremul), frame.Bgra);
        return Scale(image, size);
    }

    internal static byte[] Scale(SKImage image, int size)
    {
        var scale = Math.Min(1, (double)size / Math.Max(image.Width, image.Height));
        var width = Math.Max(1, (int)Math.Round(image.Width * scale));
        var height = Math.Max(1, (int)Math.Round(image.Height * scale));
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        surface.Canvas.Clear(SKColors.Transparent);
        surface.Canvas.DrawImage(image, SKRect.Create(width, height), new SKSamplingOptions(SKFilterMode.Linear));
        using var scaled = surface.Snapshot();
        using var png = scaled.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }
}
