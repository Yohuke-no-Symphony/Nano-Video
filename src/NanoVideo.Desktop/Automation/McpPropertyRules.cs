using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Automation;

internal static class McpPropertyRules
{
    public static (double? Minimum, double? Maximum, string? Unit) Range(CompositionField field)
    {
        if (field.Toggle)
        {
            return (0, 1, null);
        }
        if (field.Color)
        {
            return (0, uint.MaxValue, "argb");
        }
        return field.Address.Target.Property switch
        {
            "Opacity" or "Reveal" or "StrokeEnd" or "Match" => (0, 1, "ratio"),
            "FontSize" => (1, 8192, "px"),
            LayerChannels.LAYOUT_SIZE when field.Layout == NumericLayout.Size => (1, null, "px"),
            "LineHeight" => (.5, 5, "ratio"),
            "Tracking" => (-1024, 4096, "px"),
            "FillBlur" or "OutlineBlur" or "OutlineWidth" or "ShadowBlur" or "StrokeWidth" => (0, 2048, "px"),
            "Rotation" => (null, null, "degrees"),
            "Volume" => (0, null, "gain"),
            "Position" or "ShadowOffset" => (null, null, "px"),
            "MaskOffset" => (-32768, 32768, "px"),
            "MaskWidth" or "MaskHeight" => (0, 32768, "px"),
            "MaskFeather" => (0, 256, "px"),
            "Glow" => (0, 128, "px"),
            "Radius" => (0, 8192, "px"),
            "Rise" => (-8192, 8192, "px"),
            "Alignment" or "VerticalAlignment" => (0, 2, null),
            "Weight" => (1, 1000, null),
            "FaceIndex" => (0, null, null),
            _ => (null, null, null)
        };
    }

    public static PropertyValue CheckValue(CompositionField field, PropertyValue value)
    {
        var (min, max, _) = Range(field);
        var key = field.Address.Target.Property;
        if (!value.IsValid || value.Count != field.Value?.Count ||
            Enumerable.Range(0, value.Count).Any(i => value[i] < min || value[i] > max) ||
            (field.Color || field.Toggle || key is "Weight" or "Width" or "FaceIndex" or "Alignment" or "VerticalAlignment" or "WrapMode") &&
            value.X != Math.Truncate(value.X))
        {
            throw McpInputs.Invalid("value");
        }
        return value;
    }

    public static string FieldKey(string field) => field.StartsWith("Textures.", StringComparison.Ordinal)
        ? field["Textures.".Length..] : field.StartsWith("Bindings.", StringComparison.Ordinal)
            ? field["Bindings.".Length..] : field;

    public static object? VariableValue(BlackboardValue value) =>
        value.Value is { } number ? Channels(number) : value.Text is not null ? value.Text : value.AssetId;

    public static object Channels(PropertyValue value) =>
        value.Count == 1 ? value.X : Enumerable.Range(0, value.Count).Select(i => value[i]).ToArray();

    public static AssetReferenceField Reference(StudioController studio, ProjectDocument document, Guid objectId, string field,
        McpPropertyTarget? target = null, Guid? graphId = null)
    {
        var nested = target?.Outer;
        var name = nested is null ? field : FieldKey(field);
        try
        {
            return studio.DescribeReference(document, nested?.Id ?? objectId, name,
                nested is null ? null : target!.Address(name), graphId);
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or InvalidDataException or JsonException)
        {
            throw new McpFailure("invalid_reference", error.Message, new { objectId, field });
        }
    }

    public static IEnumerable<Guid> Consumers(ProjectDocument document, ProjectResource resource, string key)
    {
        foreach (var sequence in ProjectReferences.Sequences(document))
        {
            if (resource.Extension == ".nvstyle")
            {
                foreach (var clip in sequence.Tracks.SelectMany(t => t.Clips))
                {
                    if (clip.Text is { } text && text.StyleId == resource.Id && !text.Overrides.Contains(key))
                    {
                        yield return clip.Id;
                    }
                }
            }
            else if (resource.Extension == ".nvmat")
            {
                foreach (var effect in ProjectReferences.Effects(sequence))
                {
                    if (effect.Material is { } material && material.MaterialId == resource.Id &&
                        !material.Values.ContainsKey(key) && !material.Textures.ContainsKey(key) &&
                        !effect.Parameters.ContainsKey(key) && !effect.VectorParameters.ContainsKey(key) &&
                        effect.ExtendedParameters?.ContainsKey(key) != true)
                    {
                        yield return effect.Id;
                    }
                }
            }
        }
        foreach (var node in document.Graphs.SelectMany(g => g.Graph.Nodes).Where(n => n.MaterialId == resource.Id))
        {
            yield return node.Id;
        }
    }

    public static IEnumerable<CompositionField> StyleFields(ProjectDocument document, ProjectResource resource)
    {
        var style = SharedStyle(resource);
        var text = TextStyles.Apply(new(""), style);
        var clip = new Clip(resource.Id, resource.Name, ClipKind.Text, 0, 1) { Text = text };
        var track = new Track(Guid.NewGuid(), resource.Name, TrackKind.Standard) { Clips = [clip] };
        var projection = document with { Sequence = new() { Tracks = [track] } };
        return CompositionProperties.Fields(projection, objectId: resource.Id).Where(field =>
            typeof(TextStyle).GetProperty(field.Address.Target.Property) is not null);
    }

    public static TextStyle SharedStyle(ProjectResource resource) =>
        JsonSerializer.Deserialize<TextStyleAsset>(resource.Source)?.Style ??
            throw new McpFailure("invalid_reference", "Invalid text style.");
}
