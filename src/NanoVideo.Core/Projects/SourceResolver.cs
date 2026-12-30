using NanoVideo.Core.Graph;

namespace NanoVideo.Core.Projects;

/// <summary>Resolves media inputs per effect instance. Uses node defaults only when the instance specifies no source.</summary>
public static class SourceResolver
{
    public static AssetKind? InputKind(VisualNode node) => node.Kind switch
    {
        "Audio" => AssetKind.Audio,
        "Midi" => AssetKind.Midi,
        "Image" => AssetKind.Image,
        "GraphInput" or "EffectInput" when node.Ports is [{ Type: "Audio" }] => AssetKind.Audio,
        "GraphInput" or "EffectInput" when node.Ports is [{ Type: "Notes" }] => AssetKind.Midi,
        "GraphInput" or "EffectInput" when node.Ports is [{ Type: "Layer" or "Texture2D" }] &&
            !node.Settings.ContainsKey("Role") => AssetKind.Image,
        _ => null
    };

    public static Guid[] Resolve(EffectInstance? instance, VisualNode node)
    {
        if (instance is null)
        {
            return node.AssetId is { } id && id != Guid.Empty ? [id] : [];
        }
        var key = node.Id.ToString("N");
        if (!instance.Bindings.ContainsKey(key) && instance.Bindings.ContainsKey(node.Id.ToString()))
        {
            key = node.Id.ToString();
        }
        return instance.Sources(key, node.AssetId);
    }

    public static IEnumerable<Clip> Clips(TimelineSequence sequence, Guid[] sources, AssetKind kind) =>
        sequence.Tracks.Where(track => track.Kind == TrackKind.Standard)
            .SelectMany(track => track.Clips.Where(clip =>
                (sources.Contains(track.Id) || sources.Contains(clip.Id)) && SourceCompatibility.Accepts(kind, clip)));

    public static ProjectAsset[] Assets(ProjectDocument document, EffectInstance? instance, VisualNode node)
    {
        if (InputKind(node) is not { } kind || Resolve(instance, node) is not { Length: > 0 } sources)
        {
            return [];
        }
        var ids = sources.Concat(Clips(document.Sequence, sources, kind).Select(clip => clip.AssetId).OfType<Guid>())
            .ToHashSet();
        return document.Assets.Where(asset => ids.Contains(asset.Id) && SourceCompatibility.Accepts(kind, asset.Kind))
            .ToArray();
    }
}
