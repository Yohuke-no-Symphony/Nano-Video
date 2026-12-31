namespace NanoVideo.Core.Projects;

/// <summary>Evaluates animated text, shape and mask properties on a clip.</summary>
public static class LayerChannels
{
    public const string LAYOUT_SIZE = "LayoutSize";

    public static bool HasLayout(Clip clip) => clip.Kind is ClipKind.Image or ClipKind.Video or
        ClipKind.Text or ClipKind.Shape or ClipKind.Composition or ClipKind.Rig;

    public static bool IsVector(string? property) => RigChannels.IsVector(property) || property is LAYOUT_SIZE or "MaskOffset" or "ShadowOffset";

    public static IEnumerable<string> Properties(Clip clip)
    {
        if (HasLayout(clip))
        {
            yield return LAYOUT_SIZE;
        }
        if (clip.Rig is { } rig)
        {
            foreach (var key in rig.Overrides.Keys.Concat(clip.Curves.Select(c => c.Property)).Where(RigChannels.IsChannel).Distinct())
            {
                yield return key;
            }
        }
        if (clip.Text is not null)
        {
            yield return "FontSize";
            yield return "Tracking";
            yield return "LineHeight";
            yield return "FillBlur";
            yield return "OutlineWidth";
            yield return "OutlineBlur";
            yield return "ShadowBlur";
            yield return "ShadowOffset";
            yield return "Reveal";
            yield return "Rise";
        }
        if (clip.Shape is not null)
        {
            yield return "StrokeWidth";
            yield return "StrokeEnd";
            yield return "Radius";
            yield return "Glow";
        }
        if (clip.Mask is not null)
        {
            yield return "MaskOffset";
            yield return "MaskWidth";
            yield return "MaskHeight";
            yield return "MaskFeather";
        }
    }

    public static bool Supports(string property) =>
        RigChannels.IsChannel(property) || property is LAYOUT_SIZE or "LineHeight" or "FillBlur" or "OutlineWidth" or "OutlineBlur" or "ShadowBlur" or "ShadowOffset"
            or "FontSize" or "Tracking" or "Reveal" or "Rise" or "StrokeWidth" or "StrokeEnd" or "Radius"
            or "Glow" or "MaskOffset" or "MaskOffsetX" or "MaskOffsetY" or "MaskWidth" or "MaskHeight" or "MaskFeather";

    public static Vector2 VectorValue(Clip clip, string property, ProjectDocument? document = null) => property switch
    {
        _ when RigChannels.IsVector(property) => clip.Rig?.Overrides.GetValueOrDefault(property) is { Count: 2 } pair ? pair.Vector : default,
        LAYOUT_SIZE when clip.Box is { } box => new(box.Width, box.Height),
        LAYOUT_SIZE when document is not null => new(document.Width, document.Height),
        "ShadowOffset" => clip.Text?.ShadowOffset ?? default,
        "MaskOffset" => clip.Mask?.Offset ?? default,
        _ => throw new ArgumentOutOfRangeException(nameof(property))
    };

    public static Clip With(Clip clip, string property, Vector2 value) => property switch
    {
        _ when RigChannels.IsVector(property) && clip.Rig is { } rig => clip with { Rig = rig.With(property, value) },
        LAYOUT_SIZE when HasLayout(clip) => clip with
        {
            Box = new(Math.Max(1, value.X), Math.Max(1, value.Y), clip.Box?.Fit ?? ImageFit.Cover)
        },
        "ShadowOffset" when clip.Text is { } text => clip with { Text = TextStyles.Change(text, text with { ShadowOffset = value }, [property]) },
        "MaskOffset" when clip.Mask is { } mask => clip with
        {
            Mask = mask with { Offset = new(Math.Clamp(value.X, -32768, 32768), Math.Clamp(value.Y, -32768, 32768)) }
        },
        _ => clip
    };

    public static double Value(Clip clip, string property) => property switch
    {
        _ when RigChannels.IsChannel(property) => clip.Rig?.Overrides.GetValueOrDefault(property).X ?? 0,
        "FontSize" => clip.Text?.FontSize ?? 0,
        "LineHeight" => clip.Text?.LineHeight ?? 0,
        "FillBlur" => clip.Text?.FillBlur ?? 0,
        "OutlineWidth" => clip.Text?.OutlineWidth ?? 0,
        "OutlineBlur" => clip.Text?.OutlineBlur ?? 0,
        "ShadowBlur" => clip.Text?.ShadowBlur ?? 0,
        "Tracking" => clip.Text?.Tracking ?? 0,
        "Reveal" => clip.Text?.Reveal ?? 0,
        "Rise" => clip.Text?.Rise ?? 0,
        "StrokeWidth" => clip.Shape?.StrokeWidth ?? 0,
        "StrokeEnd" => clip.Shape?.StrokeEnd ?? 0,
        "Radius" => clip.Shape?.Radius ?? 0,
        "Glow" => clip.Shape?.Glow ?? 0,
        "MaskOffsetX" => clip.Mask?.OffsetX ?? 0,
        "MaskOffsetY" => clip.Mask?.OffsetY ?? 0,
        "MaskWidth" => clip.Mask?.Width ?? 0,
        "MaskHeight" => clip.Mask?.Height ?? 0,
        "MaskFeather" => clip.Mask?.Feather ?? 0,
        _ => throw new ArgumentOutOfRangeException(nameof(property))
    };

    public static Clip With(Clip clip, string property, double value) => property switch
    {
        _ when RigChannels.IsChannel(property) && clip.Rig is { } rig => clip with { Rig = rig.With(property, value) },
        "LineHeight" when clip.Text is { } item =>
            clip with { Text = TextStyles.Change(item, item with { LineHeight = Math.Clamp(value, .5, 5) }, [property]) },
        "FillBlur" when clip.Text is { } item =>
            clip with { Text = TextStyles.Change(item, item with { FillBlur = Math.Clamp(value, 0, 2048) }, [property]) },
        "OutlineWidth" when clip.Text is { } item =>
            clip with { Text = TextStyles.Change(item, item with { OutlineWidth = Math.Clamp(value, 0, 2048) }, [property]) },
        "OutlineBlur" when clip.Text is { } item =>
            clip with { Text = TextStyles.Change(item, item with { OutlineBlur = Math.Clamp(value, 0, 2048) }, [property]) },
        "ShadowBlur" when clip.Text is { } item =>
            clip with { Text = TextStyles.Change(item, item with { ShadowBlur = Math.Clamp(value, 0, 2048) }, [property]) },
        "FontSize" when clip.Text is { } item =>
            clip with { Text = TextStyles.Change(item, item with { FontSize = Math.Clamp(value, 1, 8192) }, [property]) },
        "Tracking" when clip.Text is { } item =>
            clip with { Text = TextStyles.Change(item, item with { Tracking = Math.Clamp(value, -1024, 4096) }, [property]) },
        "Reveal" when clip.Text is { } item =>
            clip with { Text = item with { Reveal = Math.Clamp(value, 0, 1) } },
        "Rise" when clip.Text is { } item =>
            clip with { Text = item with { Rise = Math.Clamp(value, -8192, 8192) } },
        "StrokeWidth" when clip.Shape is { } item =>
            clip with { Shape = item with { StrokeWidth = Math.Clamp(value, 0, 2048) } },
        "StrokeEnd" when clip.Shape is { } item =>
            clip with { Shape = item with { StrokeEnd = Math.Clamp(value, 0, 1) } },
        "Radius" when clip.Shape is { } item =>
            clip with { Shape = item with { Radius = Math.Clamp(value, 0, 8192) } },
        "Glow" when clip.Shape is { } item =>
            clip with { Shape = item with { Glow = Math.Clamp(value, 0, 128) } },
        "MaskOffsetX" when clip.Mask is { } item =>
            clip with { Mask = item with { OffsetX = Math.Clamp(value, -32768, 32768) } },
        "MaskOffsetY" when clip.Mask is { } item =>
            clip with { Mask = item with { OffsetY = Math.Clamp(value, -32768, 32768) } },
        "MaskWidth" when clip.Mask is { } item =>
            clip with { Mask = item with { Width = Math.Clamp(value, 0, 32768) } },
        "MaskHeight" when clip.Mask is { } item =>
            clip with { Mask = item with { Height = Math.Clamp(value, 0, 32768) } },
        "MaskFeather" when clip.Mask is { } item =>
            clip with { Mask = item with { Feather = Math.Clamp(value, 0, 256) } },
        _ => clip
    };

    public static Clip At(Clip clip, VideoTime seconds)
    {
        foreach (var curve in clip.Curves)
        {
            if (curve.Keys.Length > 0 && Supports(curve.Property))
            {
                clip = curve.IsVector ? With(clip, curve.Property, curve.EvaluateVector(seconds))
                    : With(clip, curve.Property, curve.Evaluate(seconds));
            }
        }
        return clip;
    }
}
