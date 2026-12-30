using NanoVideo.Pipeline;
using SkiaSharp;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Startup;

internal static class TemplatePreview
{
    private const int THUMBNAIL_WIDTH = 384;
    private const int THUMBNAIL_HEIGHT = 216;

    public static ProjectFile? Source(ProjectChoice? choice, ProjectFile? template)
    {
        if (choice?.Template is not { BuiltIn: true, IsTemplate: true } entry || template is null ||
            template.Path != entry.Path || template.Document.FormatVersion != ProjectDocument.CURRENT_VERSION ||
            template.Document.Assets.Length > 0 || template.Document.Sequence.Tracks.Length == 0 ||
            template.Document.Scripts.Length > 0 || template.Document.Graphs.Any(g => ScriptSources.Enumerate(g.Graph).Any()))
        {
            return null;
        }
        return template;
    }

    public static string Inputs(ProjectChoice? choice, ProjectFile? template)
    {
        if (choice?.Blank == true || template is null)
        {
            return "";
        }
        var tracks = template.Document.Sequence.Tracks;
        return UiLanguage.Format("TemplateSummary", tracks.Length, tracks.Sum(t => t.Clips.Length));
    }

    public static async Task<byte[]> RenderAsync(ProjectFile file, CancellationToken token,
        int seconds = LibraryEntry.DEFAULT_PREVIEW_SECONDS)
    {
        using var pipeline = await FramePipeline.LoadAsync(file, token).ConfigureAwait(false);
        var rate = file.Document.FrameRate;
        var index = (long)seconds * rate.Numerator / rate.Denominator;
        var draw = await pipeline.EvaluateAsync(new(index, rate), token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        using var surface = SKSurface.Create(new SKImageInfo(THUMBNAIL_WIDTH, THUMBNAIL_HEIGHT));
        var canvas = surface.Canvas;
        var size = pipeline.Size;
        var scale = Math.Min((float)THUMBNAIL_WIDTH / size.Width, (float)THUMBNAIL_HEIGHT / size.Height);
        canvas.Clear(SKColors.Transparent);
        canvas.Translate((THUMBNAIL_WIDTH - size.Width * scale) / 2, (THUMBNAIL_HEIGHT - size.Height * scale) / 2);
        canvas.Scale(scale);
        canvas.ClipRect(SKRect.Create(size.Width, size.Height));
        draw(canvas);
        using var snapshot = surface.Snapshot();
        using var data = snapshot.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
