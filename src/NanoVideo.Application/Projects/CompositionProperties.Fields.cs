using System.Reflection;
using System.Text.Json;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

public static partial class CompositionProperties
{
    private static readonly Dictionary<string, PropertyInfo> typography = typeof(TextStyle).GetProperties()
        .Where(p => p.PropertyType != typeof(Guid?) && p.Name != nameof(TextStyle.Family) &&
            !LayerChannels.Supports(p.Name)).ToDictionary(p => p.Name);

    private static AssetKind? AssetType(Clip clip) => clip.Kind switch
    {
        ClipKind.Image => AssetKind.Image,
        ClipKind.Video => AssetKind.Video,
        ClipKind.Audio => AssetKind.Audio,
        ClipKind.Midi => AssetKind.Midi,
        _ => null
    };

    public static ProjectDocument Context(ProjectDocument document, CompositionAddress address)
    {
        foreach (var id in address.InstancePath)
        {
            var next = document.Sequence.Tracks.SelectMany(t => t.Clips).FirstOrDefault(c => c.Id == id)
                ?? throw new InvalidDataException(LanguageCatalog.Get("CompositionMissingProperty"));
            document = CompositionGraph.Resolve(document, next);
        }
        return document;
    }

    /// <summary>Enumerates existing properties. Filter by exposed items to avoid generating previews for unrelated subtrees and shaders.</summary>
    public static IEnumerable<CompositionField> Fields(ProjectDocument document,
        Func<MaterialAsset, IEnumerable<(string Name, string Label, PropertyValue? Default)>?>? shader = null,
        IReadOnlyCollection<CompositionAddress>? filter = null, Guid? objectId = null,
        Func<Guid, GraphAsset?>? preset = null)
    {
        var requested = filter?.ToHashSet();
        var seen = new HashSet<Guid>();
        var layers = new Stack<(ProjectDocument Document, Guid[] Path, string Prefix)>();
        layers.Push((document, [], ""));
        while (layers.TryPop(out var item))
        {
            var (current, path, prefix) = item;
            if (requested is not null && !requested.Any(a => a.InstancePath.AsSpan().StartsWith(path)))
            {
                continue;
            }
            bool Include(Guid id) => (objectId is null || objectId == id) && (requested is null || requested.Any(a =>
                a.Target.ObjectId == id && a.InstancePath.AsSpan().SequenceEqual(path)));
            foreach (var track in current.Sequence.Tracks)
            {
                var trackName = prefix + track.Name;
                if (Include(track.Id))
                {
                    foreach (var field in LayerFields(current, track, null, path, trackName))
                    {
                        if (requested is null || requested.Contains(field.Address))
                        {
                            yield return field;
                        }
                    }
                }
                foreach (var clip in track.Clips)
                {
                    var name = trackName + " / " + clip.Name;
                    if (Include(clip.Id))
                    {
                        foreach (var field in LayerFields(current, track, clip, path, name))
                        {
                            if (requested is null || requested.Contains(field.Address))
                            {
                                yield return field;
                            }
                        }
                    }
                    if (objectId is null && clip.CompositionId is { } child && !path.Contains(clip.Id) &&
                        (requested is null || requested.Any(a => a.InstancePath.Length > path.Length &&
                            a.InstancePath.AsSpan().StartsWith(path) && a.InstancePath[path.Length] == clip.Id)) &&
                        current.Timelines.Any(t => t.Id == child))
                    {
                        layers.Push((CompositionGraph.Resolve(current, clip), [.. path, clip.Id], name + " / "));
                    }
                }
                seen.Clear();
                foreach (var effect in track.Effects.Concat(track.Transitions.Select(t => t.Effect))
                    .Concat(track.Clips.SelectMany(c => c.Generator is { } generator ? c.Effects.Append(generator) : c.Effects)))
                {
                    if (!Include(effect.Id) || !seen.Add(effect.Id))
                    {
                        continue;
                    }
                    var layer = track.Clips.FirstOrDefault(c => c.Generator?.Id == effect.Id || c.Effects.Any(e => e.Id == effect.Id));
                    var name = layer is null ? trackName : trackName + " / " + layer.Name;
                    foreach (var field in EffectFields(current, effect, path, name, shader, preset))
                    {
                        if (requested is null || requested.Contains(field.Address))
                        {
                            yield return field;
                        }
                    }
                }
            }
        }
    }

    private static IEnumerable<CompositionField> LayerFields(ProjectDocument document, Track track, Clip? clip,
        Guid[] path, string owner)
    {
        CompositionField Field(string name) => new(new(new(clip?.Id ?? track.Id, name), path), owner);
        CompositionField Number(string name, PropertyValue value, bool drivers = true) => Field(name) with
        {
            Value = value, Drivable = drivers, Animatable = true,
            Layout = name == LayerChannels.LAYOUT_SIZE ? NumericLayout.Size : NumericLayout.For(value.Count),
            Keys = (clip?.Curves ?? track.Curves).FirstOrDefault(c => c.Property == name)?.Keys ?? [],
            Drivers = (clip?.Drivers ?? track.Drivers).GetValueOrDefault(name, [])
        };
        if (clip?.HasPicture ?? track.Kind == TrackKind.Group)
        {
            var transform = clip?.Transform ?? track.Transform;
            yield return Number(nameof(transform.Position), transform.Position);
            yield return Number(nameof(transform.Scale), transform.Scale);
            yield return Number(nameof(transform.Rotation), transform.Rotation);
            yield return Number(nameof(transform.Anchor), transform.Anchor);
            yield return Number(nameof(transform.Opacity), transform.Opacity);
            yield return Field(nameof(ClipTransform.BlendMode)) with
            {
                Choices = Enum.GetNames<BlendMode>(), Value = (int)transform.BlendMode
            };
        }
        if (clip is null || clip.HasSound)
        {
            yield return Number(nameof(Clip.Volume), clip?.Volume ?? track.Volume, false);
        }
        if (clip is null)
        {
            yield break;
        }
        foreach (var input in TimelineBlackboardEditor.InputFields(document, clip))
        {
            yield return input with { Address = new(input.Address.Target, path), Owner = owner };
        }
        if (clip.Box is not null || clip.Kind is ClipKind.Image or ClipKind.Video)
        {
            yield return Field(nameof(LayerBox.Fit)) with
            {
                Choices = Enum.GetNames<ImageFit>(), Value = (int)(clip.Box?.Fit ?? ImageFit.Cover)
            };
        }
        if (AssetType(clip) is { } type)
        {
            yield return Field(nameof(Clip.AssetId)) with { AssetKind = type, AssetId = clip.AssetId };
        }
        if (clip.Kind is ClipKind.Image or ClipKind.Video)
        {
            yield return Field(nameof(Clip.Focus)) with { Value = clip.Focus };
        }
        if (clip.Text is { } text)
        {
            var resolved = TextStyles.Resolve(text, document.Resources);
            clip = clip with { Text = resolved };
            yield return Field(nameof(TextLayer.Content)) with { Text = text.Content };
            yield return Field(nameof(TextStyle.FontAssetId)) with { ProjectFont = true, AssetId = resolved.FontAssetId ?? DefaultFonts.SansId };
            foreach (var (name, property) in typography)
            {
                var value = property.GetValue(resolved);
                yield return Field(name) with
                {
                    Value = new PropertyValue(Convert.ToDouble(value)), Toggle = value is bool, Color = value is uint,
                    Choices = property.PropertyType.IsEnum ? Enum.GetNames(property.PropertyType) : []
                };
            }
        }
        if (clip.Shape is { } shape)
        {
            yield return Field(nameof(shape.Fill)) with { Value = shape.Fill, Color = true };
            yield return Field(nameof(shape.Stroke)) with { Value = shape.Stroke, Color = true };
            if (shape.GradientEnd is { } end)
            {
                yield return Field(nameof(shape.GradientEnd)) with { Value = end, Color = true };
                yield return Field(nameof(shape.Radial)) with { Value = shape.Radial ? 1 : 0, Toggle = true };
            }
            if (shape.Kind == VectorKind.Path)
            {
                yield return Field(nameof(shape.Closed)) with { Value = shape.Closed ? 1 : 0, Toggle = true };
            }
        }
        if (clip.Mask is { } mask)
        {
            yield return Field(nameof(mask.Inverted)) with { Value = mask.Inverted ? 1 : 0, Toggle = true };
        }
        foreach (var key in LayerChannels.Properties(clip))
        {
            yield return Number(key, LayerChannels.IsVector(key)
                ? new PropertyValue(LayerChannels.VectorValue(clip, key, document)) : new PropertyValue(LayerChannels.Value(clip, key)));
        }
    }

    private static IEnumerable<CompositionField> EffectFields(ProjectDocument document, EffectInstance effect,
        Guid[] path, string owner, Func<MaterialAsset, IEnumerable<(string Name, string Label, PropertyValue? Default)>?>? shader,
        Func<Guid, GraphAsset?>? preset)
    {
        var graph = effect.UsesGraph ? document.Graphs.FirstOrDefault(g => g.Id == effect.GraphId) ??
            preset?.Invoke(effect.GraphId) : null;
        var resource = document.Resources.FirstOrDefault(r => r.Id == effect.Material?.MaterialId && !r.Missing);
        var descriptor = ComponentCatalog.Get(effect.Role);
        var title = owner + " / " + (graph?.Name ?? resource?.Name ?? LanguageCatalog.Get(descriptor.LabelId));
        CompositionField Field(string key, string label) => new(new(new(effect.Id, key), path), title) { Label = label };
        CompositionField Number(string key, string label, PropertyValue value) => Field(key, label) with
        {
            Value = value, Animatable = NumericLayout.For(value.Count).CanAnimate, Drivable = true,
            Keys = effect.Curves.FirstOrDefault(c => c.Property == key)?.Keys ?? [],
            Drivers = effect.Drivers.GetValueOrDefault(key, [])
        };
        var known = new HashSet<string>();
        foreach (var parameter in descriptor.Parameters)
        {
            known.Add(parameter.Key);
            var value = parameter.Default.Count == 1
                ? new PropertyValue(effect.Parameters.GetValueOrDefault(parameter.Key, parameter.Default.Scalar))
                : new PropertyValue(effect.VectorParameters.GetValueOrDefault(parameter.Key, parameter.Default.Vector));
            yield return Number(parameter.Key, LanguageCatalog.Get(parameter.LabelId), value);
        }
        if (effect.Material is { } material)
        {
            MaterialAsset? asset = null;
            if (resource is not null)
            {
                try
                {
                    asset = JsonSerializer.Deserialize<MaterialAsset>(resource.Source);
                }
                catch (JsonException)
                {
                    // Existing instance values remain editable if the shared material cannot be read.
                }
            }
            var fields = new Dictionary<string, (string Label, PropertyValue? Value, Guid? AssetId)>();
            var reflected = asset is null ? null : shader?.Invoke(asset);
            if (reflected is not null)
            {
                foreach (var property in reflected)
                {
                    fields[property.Name] = (property.Label, property.Default, null);
                }
            }
            // A null result means reflection failed, so allow offline edits. A successful empty result is a valid parameter list.
            bool Accepts(string key, int? channels) =>
                !(effect.Role == EffectRole.VisualEffect && Guid.TryParse(key, out _)) &&
                (reflected is null || fields.TryGetValue(key, out var field) && field.Value?.Count == channels);
            foreach (var (key, values) in (asset?.Values ?? []).Concat(material.Values))
            {
                if (values.Length is >= 1 and <= 4 && Accepts(key, values.Length))
                {
                    fields[key] = (fields.GetValueOrDefault(key).Label ?? key, PropertyValue.From(values), null);
                }
            }
            foreach (var (key, id) in (asset?.Textures ?? []).Concat(material.Textures))
            {
                if (Accepts(key, null))
                {
                    fields[key] = (fields.GetValueOrDefault(key).Label ?? key, null, id);
                }
            }
            foreach (var (key, value) in effect.Parameters)
            {
                if (Accepts(key, 1))
                {
                    fields[key] = (fields.GetValueOrDefault(key).Label ?? key, value, null);
                }
            }
            foreach (var (key, value) in effect.VectorParameters)
            {
                if (Accepts(key, 2))
                {
                    fields[key] = (fields.GetValueOrDefault(key).Label ?? key, value, null);
                }
            }
            foreach (var (key, value) in effect.ExtendedParameters ?? [])
            {
                if (Accepts(key, value.Count))
                {
                    fields[key] = (fields.GetValueOrDefault(key).Label ?? key, value, null);
                }
            }
            foreach (var (key, property) in fields)
            {
                known.Add(key);
                yield return property.Value is { } value ? Number(key, property.Label, value) :
                    Field(key, property.Label) with
                    {
                        AssetKind = document.Assets.FirstOrDefault(a => a.Id == property.AssetId)?.Kind ?? AssetKind.Image,
                        AlternativeAssetKind = document.Assets.Any(a => a.Id == property.AssetId && a.Kind == AssetKind.Video)
                            ? AssetKind.Image : AssetKind.Video,
                        AssetId = property.AssetId
                    };
            }
            if (effect.Role != EffectRole.VisualEffect)
            {
                yield break;
            }
        }
        foreach (var node in graph?.Graph.Nodes ?? [])
        {
            var key = node.Id.ToString("N");
            if (SourceResolver.InputKind(node) is { } kind)
            {
                yield return Field(key, node.Label) with
                {
                    AssetKind = kind, AssetId = SourceResolver.Resolve(effect, node).Cast<Guid?>().FirstOrDefault()
                };
            }
            else if (GraphInputDefaults.TryGet(node, out var fallback))
            {
                known.Add(key);
                PropertyValue value = fallback.Count switch
                {
                    1 => effect.Parameters.GetValueOrDefault(key, fallback.Scalar),
                    2 => effect.VectorParameters.GetValueOrDefault(key, fallback.Vector),
                    _ => effect.ExtendedParameters?.GetValueOrDefault(key, fallback) ?? fallback
                };
                yield return Number(key, node.Label, value) with
                {
                    Layout = value.Count == 4 && node.Settings.GetValueOrDefault("Widget") == "color"
                        ? NumericLayout.Color : NumericLayout.For(value.Count)
                };
            }
        }
        foreach (var (key, value) in effect.Parameters.Where(p => !known.Contains(p.Key)))
        {
            yield return Number(key, key, value);
        }
        foreach (var (key, value) in effect.VectorParameters.Where(p => !known.Contains(p.Key)))
        {
            yield return Number(key, key, value);
        }
    }
}
