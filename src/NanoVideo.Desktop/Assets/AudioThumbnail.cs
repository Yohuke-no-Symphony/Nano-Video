using NanoVideo.Media;
using NanoVideo.Core.Projects;
using SkiaSharp;

namespace NanoVideo.Desktop.Assets;

internal static class AudioThumbnail
{
    internal static async Task<byte[]> RenderAsync(string path, int size, CancellationToken token,
        string? directory = null, MediaImportSettings? settings = null)
    {
        var peaks = directory is null || settings is { Preload: false, ProcessesAudio: false }
            ? await AudioOverview.ReadPeaksAsync(path, size, token).ConfigureAwait(false)
            : await CachedPeaksAsync(directory, path, size, settings, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        var height = Math.Max(1, size / 2);
        using var surface = SKSurface.Create(new SKImageInfo(size, height));
        surface.Canvas.Clear(SKColors.Transparent);
        using var paint = new SKPaint { Color = new SKColor(0x66, 0xDD, 0xA6) };
        var center = height * .5f;
        var baseline = Math.Max(1, height / 48);
        for (var x = 0; x < size; x++)
        {
            var radius = Math.Max(baseline, Math.Min(1, peaks[x]) * height * .46f);
            surface.Canvas.DrawRect(x, center - radius, 1, radius * 2, paint);
        }
        using var image = surface.Snapshot();
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    private static async Task<float[]> CachedPeaksAsync(string directory, string path, int size,
        MediaImportSettings? settings, CancellationToken token)
    {
        using var audio = await new TimelineAnalysisStore(directory, settings).OpenAsync(path, token).ConfigureAwait(false);
        var peaks = new float[size];
        var buffer = new float[16384];
        for (long first = 0; first < audio.SampleCount; first += buffer.Length / 2)
        {
            token.ThrowIfCancellationRequested();
            audio.ReadSamples(first, buffer);
            var count = (int)Math.Min(buffer.Length / 2, audio.SampleCount - first);
            for (var i = 0; i < count; i++)
            {
                var column = (int)((first + i) * size / audio.SampleCount);
                var peak = Math.Max(Math.Abs(buffer[2 * i]), Math.Abs(buffer[2 * i + 1]));
                peaks[column] = Math.Max(peak, peaks[column]);
            }
        }
        return peaks;
    }
}
