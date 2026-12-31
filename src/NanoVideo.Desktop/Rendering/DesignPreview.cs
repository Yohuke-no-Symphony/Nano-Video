using Avalonia.Media.Imaging;
using Avalonia.Platform;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Rendering;

internal sealed class DesignPreview : IDisposable
{
    private readonly VersionSnapshot snapshot;
    private readonly IFrameSession pipeline;

    private DesignPreview(VersionSnapshot snapshot, IFrameSession pipeline)
    {
        this.snapshot = snapshot;
        this.pipeline = pipeline;
    }

    internal Guid TimelineId => snapshot.File.Document.TimelineId;
    internal FrameRate Rate => snapshot.File.Document.FrameRate;
    internal VideoTime Duration => pipeline.Duration;

    internal static async Task<DesignPreview> OpenAsync(ProjectFile file, Guid timelineId, bool trusted, CancellationToken token,
        Action<ScriptLog>? log = null)
    {
        var document = timelineId == file.Document.TimelineId ? file.Document : TimelineFiles.Select(file.Document, timelineId);
        var snapshot = await VersionExport.FreezeDesignAsync(file with { Document = document }, token).ConfigureAwait(false);
        try
        {
            var pipeline = await FramePipeline.LoadAsync(snapshot.File, token, trusted).ConfigureAwait(false);
            if (log is not null)
            {
                pipeline.ScriptLogged += log;
            }
            return new(snapshot, pipeline);
        }
        catch
        {
            snapshot.Dispose();
            throw;
        }
    }

    internal async Task<Bitmap> DrawAsync(double seconds, CancellationToken token)
    {
        var index = (long)Math.Floor(Math.BitIncrement(seconds * Rate.Numerator / Rate.Denominator));
        var frame = new FrameContext(index, Rate) { AnimationSeconds = seconds };
        var draw = await pipeline.EvaluateAsync(frame, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        var size = pipeline.Size;
        var scale = Math.Min(1d, Math.Min(960d / size.Width, 640d / size.Height));
        var width = Math.Max(1, (int)Math.Round(size.Width * scale));
        var height = Math.Max(1, (int)Math.Round(size.Height * scale));
        using var pixels = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(pixels);
        canvas.Scale((float)width / size.Width, (float)height / size.Height);
        draw(canvas);
        canvas.Flush();
        token.ThrowIfCancellationRequested();
        return new(PixelFormat.Bgra8888, AlphaFormat.Premul, pixels.GetPixels(), new(width, height), new(96, 96), pixels.RowBytes);
    }

    public void Dispose()
    {
        try
        {
            pipeline.Dispose();
        }
        finally
        {
            snapshot.Dispose();
        }
    }
}
