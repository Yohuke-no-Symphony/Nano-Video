using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline;

public static class LayerClips
{
    public static BezierPoint[] InitialPoints(BezierPoint[] points, double width, double height) =>
        points.Length > 0 ? points :
        [
            new(0, height, 0, -height / 4, width / 4, -height / 3),
            new(width / 2, 0, -width / 5, 0, width / 5, 0),
            new(width, height, -width / 4, -height / 3, 0, -height / 4)
        ];

    public static Clip SetMask(ProjectDocument document, Clip clip, bool enabled, VectorKind? kind = null, bool? inverted = null)
    {
        if (!enabled)
        {
            return clip with { Mask = null };
        }
        if (!clip.HasPicture)
        {
            throw new InvalidOperationException(NanoVideo.Localization.LanguageCatalog.Get("ComponentConflict"));
        }
        var current = clip.Mask ?? new LayerMask
        {
            Width = clip.Box?.Width ?? document.Width, Height = clip.Box?.Height ?? document.Height
        };
        var shape = kind ?? current.Kind;
        var mask = current with
        {
            Kind = shape, Inverted = inverted ?? current.Inverted,
            Points = shape == VectorKind.Path ? InitialPoints(current.Points, current.Width, current.Height) : current.Points
        };
        return clip with { Mask = mask };
    }

    public static Clip Create(ProjectDocument document, ClipKind kind, string name, VideoTime start, VideoTime duration, string? text = null)
    {
        if (kind is not (ClipKind.Shape or ClipKind.Text or ClipKind.Adjustment or ClipKind.Empty))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }
        var isText = kind == ClipKind.Text;
        return new(Guid.NewGuid(), name, kind, start, duration)
        {
            Text = isText ? new(text ?? name) { FontAssetId = DefaultFonts.SansId, FontSize = Math.Max(1, document.Height * .08) } : null,
            Shape = kind == ClipKind.Shape ? new() { Fill = 0xFF73D8C1 } : null,
            Box = kind is ClipKind.Adjustment or ClipKind.Empty ? null : isText
                ? new(document.Width * .65, document.Height * .2) : new(document.Width * .25, document.Height * .25)
        };
    }
}
