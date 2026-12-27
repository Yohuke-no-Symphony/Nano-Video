using SkiaSharp;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Projects;
using VisualMusic.Desktop.Playback;
using VisualMusic.Graph;

namespace VisualMusic.Desktop.Startup;

internal static class TemplatePreview
{
    private const int THUMBNAIL_WIDTH = 384;
    private const int THUMBNAIL_HEIGHT = 216;
    private const int SAMPLE_SECONDS = 8;

    public static ProjectFile? Source(ProjectChoice? choice, ProjectFile? template)
    {
        if (choice is null || choice.Blank)
        {
            return null;
        }
        if (choice.Template is null)
        {
            return new(Path.Combine(AppContext.BaseDirectory, "default.vmusic"),
                ProjectDocument.CreateDefault(choice.Name) with { Graph = NodeCatalog.Default() });
        }
        if (!choice.Template.BuiltIn || !choice.Template.IsTemplate || template is null ||
            template.Path != choice.Template.Path || template.Document.Assets.Length != 0 ||
            template.Document.Graph is not { Nodes.Length: > 0 } graph || ScriptTrust.Sources(graph).Any())
        {
            return null;
        }
        return template;
    }

    public static string Inputs(ProjectChoice? choice, ProjectFile? template)
    {
        if (choice?.Blank == true)
        {
            return "创建后添加节点并连接至画面输出。";
        }
        var kinds = template?.Document.Graph?.Nodes.Select(node => node.Kind).ToHashSet();
        var extra = new List<string>();
        if (kinds?.Contains("Midi") == true)
        {
            extra.Add("MIDI 或事件谱");
        }
        if (kinds?.Contains("Image") == true)
        {
            extra.Add("曲绘");
        }
        return extra.Count == 0 ? "播放时使用主音轨" : $"播放时使用主音轨\n可附加 {string.Join("、", extra)}";
    }

    public static async Task<byte[]> RenderAsync(ProjectFile file, CancellationToken token)
    {
        using var pipeline = await FramePipeline.LoadAsync(file, token).ConfigureAwait(false);
        var rate = file.Document.FrameRate;
        var index = (long)SAMPLE_SECONDS * rate.Numerator / rate.Denominator;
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
