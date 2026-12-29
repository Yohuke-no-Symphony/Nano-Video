using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline;

public static class LayerClips
{
    public static Clip Create(ProjectDocument document, ClipKind kind, string name, double start, double duration, string? text = null)
    {
        if (kind is not (ClipKind.Shape or ClipKind.Text or ClipKind.Adjustment))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }
        var isText = kind == ClipKind.Text;
        return new(Guid.NewGuid(), name, kind, start, duration)
        {
            Text = isText ? new(text ?? name) { FontSize = Math.Max(1, document.Height * .08) } : null,
            Shape = kind == ClipKind.Shape ? new() { Fill = 0xFF73D8C1 } : null,
            Box = kind == ClipKind.Adjustment ? null : isText
                ? new(document.Width * .65, document.Height * .2) : new(document.Width * .25, document.Height * .25)
        };
    }
}
