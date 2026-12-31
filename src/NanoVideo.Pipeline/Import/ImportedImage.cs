using NanoVideo.Core.Projects;
using NanoVideo.Localization;
using NanoVideo.Rendering;
using NanoVideo.Media;
using SkiaSharp;

namespace NanoVideo.Pipeline;

// Full pixels are lossless. Only interaction can use compact previews. Layout always uses original dimensions.
internal sealed class ImportedImage : IDisposable
{
    private readonly List<SKImage> levels = [];
    private readonly List<SKImage> compact = [];
    private readonly MediaImportSettings settings;

    private ImportedImage(SKImage original, MediaImportSettings settings)
    {
        this.settings = settings;
        Original = original;
        LogicalSize = new(original.Width, original.Height);
        AlphaBounds = LayerLayout.AlphaBounds(original);
    }

    internal SKImage Original { get; }
    internal SKImage Image => levels[0];
    internal bool HasMipmaps => levels.Count > 1;
    internal SKSizeI LogicalSize { get; }
    internal SKRect AlphaBounds { get; }

    private static Task<MediaCache> CacheAsync(string directory, string path, MediaImportSettings settings,
        CancellationToken token, bool force = false)
    {
        var recipe = FormattableString.Invariant(
            $"image-v2-{settings.Alpha}-{settings.BleedTransparentEdges}-{settings.MaxImageSize}-{settings.Filter}-{settings.Mipmaps}-{settings.Precision}");
        return MediaCache.OpenAsync(directory, path, recipe, token, force);
    }

    internal static async Task<SKImage> ReadTextureAsync(string directory, string path, MediaImportSettings settings,
        CancellationToken token)
    {
        settings.Validate();
        var cache = await CacheAsync(directory, path, settings, token).ConfigureAwait(false);
        var original = await ReadOriginalAsync(cache, path, settings, token).ConfigureAwait(false);
        var target = BaseSize(original, settings.MaxImageSize);
        if (target.Width == original.Width && target.Height == original.Height)
        {
            return original;
        }
        using (original)
        {
            return await LevelAsync(cache, original, target, settings.Filter, token).ConfigureAwait(false);
        }
    }

    internal static async Task<byte[]> ReadThumbnailAsync(string directory, string path, MediaImportSettings settings,
        int size, CancellationToken token)
    {
        var cache = await CacheAsync(directory, path, settings, token).ConfigureAwait(false);
        return await cache.ReadAsync("thumb", async () =>
        {
            using var image = await OpenAsync(directory, path, settings, token, false).ConfigureAwait(false);
            return image.Thumbnail(Math.Max(256, size));
        }, token).ConfigureAwait(false);
    }

    internal static async Task<ImportedImage> OpenAsync(string directory, string path, MediaImportSettings settings,
        CancellationToken token, bool warmThumbnail = false, bool force = false)
    {
        settings.Validate();
        var cache = await CacheAsync(directory, path, settings, token, force).ConfigureAwait(false);
        var image = await ReadOriginalAsync(cache, path, settings, token).ConfigureAwait(false);
        var result = new ImportedImage(image, settings);
        try
        {
            await result.BuildLevelsAsync(cache, token).ConfigureAwait(false);
            if (warmThumbnail)
            {
                _ = await cache.ReadAsync("thumb", () => Task.FromResult(result.Thumbnail(256)), token).ConfigureAwait(false);
            }
            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    private static async Task<SKImage> ReadOriginalAsync(MediaCache cache, string path, MediaImportSettings settings,
        CancellationToken token)
    {
        using var codec = SKCodec.Create(path) ?? throw Invalid(path);
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        var bytes = await cache.ReadAsync("bgra", () => Task.Run(() => Decode(codec, info, settings, token), token), token)
            .ConfigureAwait(false);
        if (bytes.LongLength != (long)info.Width * info.Height * 4)
        {
            throw Invalid(path);
        }
        return SKImage.FromPixelCopy(info, bytes);
    }

    private static SKSizeI BaseSize(SKImage original, int max)
    {
        var size = new SKSizeI(original.Width, original.Height);
        var side = Math.Max(size.Width, size.Height);
        if (max <= 0 || max >= side)
        {
            return size;
        }
        var scale = (double)max / side;
        return new(Math.Max(1, (int)Math.Round(size.Width * scale)), Math.Max(1, (int)Math.Round(size.Height * scale)));
    }

    private async Task BuildLevelsAsync(MediaCache cache, CancellationToken token)
    {
        var size = BaseSize(Original, settings.MaxImageSize);
        var current = size == LogicalSize ? Original :
            await LevelAsync(cache, Original, size, settings.Filter, token).ConfigureAwait(false);
        levels.Add(current);
        if (settings.Mipmaps)
        {
            while (size.Width > 1 || size.Height > 1)
            {
                size = new(Math.Max(1, size.Width / 2), Math.Max(1, size.Height / 2));
                current = await LevelAsync(cache, current, size, settings.Filter, token,
                    settings.Precision == PreviewPrecision.Full).ConfigureAwait(false);
                levels.Add(current);
                if (settings.Precision == PreviewPrecision.Compact)
                {
                    var encoded = await cache.ReadAsync($"{size.Width}x{size.Height}.webp", () =>
                    {
                        using var data = current.Encode(SKEncodedImageFormat.Webp, 80);
                        return Task.FromResult(data.ToArray());
                    }, token).ConfigureAwait(false);
                    compact.Add(SKImage.FromEncodedData(encoded) ?? throw Invalid("WebP"));
                }
            }
        }
    }

    private static async Task<SKImage> LevelAsync(MediaCache cache, SKImage previous, SKSizeI target,
        ImageFilter filter, CancellationToken token, bool persist = true)
    {
        token.ThrowIfCancellationRequested();
        byte[] Generate() => Scale(previous, target, filter, token);
        // Keep exact levels for paused frames but only write compressed preview levels in compact mode.
        var pixels = persist
            ? await cache.ReadAsync($"{target.Width}x{target.Height}.bgra", () => Task.FromResult(Generate()), token)
                .ConfigureAwait(false)
            : Generate();
        var info = new SKImageInfo(target.Width, target.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        if (pixels.LongLength != (long)info.Width * info.Height * 4)
        {
            throw Invalid("BGRA");
        }
        return SKImage.FromPixelCopy(info, pixels);
    }

    private static byte[] Decode(SKCodec codec, SKImageInfo info, MediaImportSettings settings, CancellationToken token)
    {
        if (settings.Alpha == ImageAlpha.Auto && !settings.BleedTransparentEdges)
        {
            using var original = SKBitmap.Decode(codec, info) ?? throw Invalid("BGRA");
            return original.Bytes;
        }
        using var straight = SKBitmap.Decode(codec, info.WithAlphaType(SKAlphaType.Unpremul)) ?? throw Invalid("BGRA");
        var pixels = straight.Bytes;
        var color = settings.BleedTransparentEdges ? new byte[pixels.Length] : pixels;
        for (var y = 0; y < info.Height; y++)
        {
            token.ThrowIfCancellationRequested();
            for (var x = 0; x < info.Width; x++)
            {
                var i = (y * info.Width + x) * 4;
                var alpha = settings.Alpha == ImageAlpha.Opaque ? 255 : pixels[i + 3];
                color[i + 3] = (byte)alpha;
                var best = i;
                if (settings.BleedTransparentEdges && alpha is > 0 and < 255)
                {
                    for (var v = Math.Max(y - 1, 0); v <= Math.Min(info.Height - 1, y + 1); v++)
                    {
                        for (var u = Math.Max(x - 1, 0); u <= Math.Min(info.Width - 1, x + 1); u++)
                        {
                            var adjacent = (v * info.Width + u) * 4;
                            if (pixels[adjacent + 3] > pixels[best + 3])
                            {
                                best = adjacent;
                            }
                        }
                    }
                }
                for (var c = 0; c < 3; c++)
                {
                    // Straight RGB on partially covered edge pixels can include the matte color.
                    var value = (double)pixels[i + c];
                    if (settings.Alpha == ImageAlpha.Premultiplied)
                    {
                        value = alpha > 0 ? value * 255 / alpha : 0;
                    }
                    if (best != i)
                    {
                        var neighbor = settings.Alpha == ImageAlpha.Premultiplied
                            ? pixels[best + c] * 255d / pixels[best + 3] : pixels[best + c];
                        value = double.Lerp(neighbor, value, alpha / 255d);
                    }
                    color[i + c] = (byte)Math.Clamp(Math.Round(value * alpha / 255), 0, alpha);
                }
            }
        }
        return color;
    }

    private static byte[] Scale(SKImage source, SKSizeI size, ImageFilter filter, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // Reduce in two-to-one stages to cover the full source footprint when a size limit skips several mips.
        if (filter == ImageFilter.HighQuality && (source.Width > size.Width * 2L || source.Height > size.Height * 2L))
        {
            var width = Math.Max(1, source.Width / 2);
            var height = Math.Max(1, source.Height / 2);
            using var half = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
            half.Canvas.Clear(SKColors.Transparent);
            half.Canvas.DrawImage(source, SKRect.Create(width, height), new SKSamplingOptions(SKFilterMode.Linear));
            using var image = half.Snapshot();
            return Scale(image, size, filter, token);
        }
        using var bitmap = new SKBitmap(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        canvas.DrawImage(source, SKRect.Create(size.Width, size.Height),
            new SKSamplingOptions(filter == ImageFilter.Nearest ? SKFilterMode.Nearest : SKFilterMode.Linear));
        return bitmap.Bytes;
    }

    internal void Draw(SKCanvas canvas, SKRect destination, int divisor = 1, bool? allowLossy = null)
    {
        var matrix = canvas.TotalMatrix;
        var width = destination.Width * float.Hypot(matrix.ScaleX, matrix.SkewY);
        var height = destination.Height * float.Hypot(matrix.ScaleY, matrix.SkewX);
        // A material input surface has already applied the raster scale to its matrix.
        // A picture recorder still uses logical coordinates and needs the pending scale.
        var pending = divisor > 1 && canvas.Surface is null ? divisor : 1;
        width = Math.Abs(width) / pending;
        height = Math.Abs(height) / pending;
        var level = Select(width, height, allowLossy ?? divisor > 1);
        var sampling = settings.Filter switch
        {
            ImageFilter.Nearest => new SKSamplingOptions(SKFilterMode.Nearest),
            ImageFilter.HighQuality when width != level.Width || height != level.Height =>
                new SKSamplingOptions(SKCubicResampler.Mitchell),
            _ => new SKSamplingOptions(SKFilterMode.Linear)
        };
        canvas.DrawImage(level, destination, sampling);
    }

    private SKImage Select(float width, float height, bool preview)
    {
        var i = 0;
        while (i + 1 < levels.Count && levels[i + 1].Width >= width && levels[i + 1].Height >= height)
        {
            i++;
        }
        return preview && i > 0 && compact.Count >= i ? compact[i - 1] : levels[i];
    }

    internal byte[] Thumbnail(int size)
    {
        var scale = Math.Min(1d, (double)size / Math.Max(Image.Width, Image.Height));
        var width = Math.Max(1, (int)Math.Round(Image.Width * scale));
        var height = Math.Max(1, (int)Math.Round(Image.Height * scale));
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        surface.Canvas.Clear(SKColors.Transparent);
        Draw(surface.Canvas, SKRect.Create(width, height));
        using var image = surface.Snapshot();
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    internal VideoFrame Frame()
    {
        using var bitmap = new SKBitmap(Image.Width, Image.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        if (!Image.ReadPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0))
        {
            throw Invalid("BGRA");
        }
        return new(Image.Width, Image.Height, 0, bitmap.Bytes);
    }

    public void Dispose()
    {
        foreach (var image in levels.Concat(compact).Append(Original).Distinct())
        {
            image.Dispose();
        }
    }

    private static InvalidDataException Invalid(string path) => new(LanguageCatalog.Format("PipelineReadArtwork", path));
}
