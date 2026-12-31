using System.Text.Json;
using System.Text.Json.Serialization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Scripting;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EditorClipAddition(Guid TrackId, Clip Clip)
{
    internal bool Allowed()
    {
        if (TrackId == Guid.Empty || Clip is not { } clip || string.IsNullOrWhiteSpace(clip.Name) ||
            !double.IsFinite(clip.End) || clip.Start < 0 || clip.Duration <= 0 || clip.AssetId == Guid.Empty ||
            clip.Transform is null || !Enum.IsDefined(clip.Transform.BlendMode) || clip.Speed <= 0 ||
            clip.Volume < 0 || clip.SourceIn < 0 || clip.FadeIn < 0 || clip.FadeOut < 0 ||
            clip.FadeIn > clip.Duration || clip.FadeOut > clip.Duration || clip.Curves is null ||
            clip.Curves.Any(curve => curve?.Keys is not { Length: > 0 } || string.IsNullOrWhiteSpace(curve.Property) ||
                curve.Keys.Any(key => key is not { IsValid: true })))
        {
            return false;
        }
        // Project only content this tool can create. Explicitly opt in future Clip fields to exclude components, effects, baked data and unrelated bindings.
        var allowed = new Clip(clip.Id, clip.Name, clip.Kind, clip.Start, clip.Duration)
        {
            RenderQueue = clip.RenderQueue,
            Box = clip.Box,
            Mask = clip.Mask,
            Transform = clip.Transform,
            Focus = clip.Focus,
            Curves = clip.Curves,
            Volume = clip.Volume,
            Muted = clip.Muted,
            FadeIn = clip.FadeIn,
            FadeOut = clip.FadeOut
        };
        switch (clip.Kind)
        {
            case ClipKind.Text when clip.Text is { Content: not null, Runs: not null, Overrides: not null } && TextTiming.Valid(clip.Text):
                allowed = allowed with { Text = clip.Text };
                break;
            case ClipKind.Shape when clip.Shape is { Points: not null }:
                allowed = allowed with { Shape = clip.Shape };
                break;
            case ClipKind.Image or ClipKind.Video or ClipKind.Audio or ClipKind.Midi when clip.AssetId.HasValue:
                allowed = allowed with
                {
                    AssetId = clip.AssetId, IncludeAudio = clip.IncludeAudio, SourceIn = clip.SourceIn,
                    SourceDuration = clip.SourceDuration, Speed = clip.Speed
                };
                break;
            case ClipKind.Adjustment:
                break;
            default:
                return false;
        }
        try
        {
            return JsonElement.DeepEquals(JsonSerializer.SerializeToElement(allowed), JsonSerializer.SerializeToElement(clip));
        }
        catch (Exception error) when (error is ArgumentException or JsonException)
        {
            return false;
        }
    }
}
