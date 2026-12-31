using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Scripting;

namespace NanoVideo.Pipeline;

/// <summary>Describes an expanded Inspector input without running the project component.</summary>
public static class ComponentBlackboard
{
    public static CompositionField? Field(ScriptComponent component, ScriptPort port) => Field(component, port, null);

    public static CompositionField? Field(ScriptComponent component, ScriptPort port, ProjectDocument? document)
    {
        if (port.IsOutput)
        {
            return null;
        }
        var field = new CompositionField(new(new(component.Id, port.Id)), port.Name) { Label = port.Name };
        if (port.ComponentDefault is { } fallback)
        {
            var value = component.Parameters.GetValueOrDefault(port.Id, fallback);
            var layout = port.Type == "Color" ? NumericLayout.Color : NumericLayout.For(value.Count);
            return field with
            {
                Value = value, Layout = layout, Animatable = layout.CanAnimate,
                Keys = component.Curves.FirstOrDefault(curve => curve.Property == port.Id)?.Keys ?? []
            };
        }
        if (port.Type == "Object")
        {
            var resource = field with { AssetId = component.Objects.TryGetValue(port.Id, out var id) ? id : null };
            if (ComponentObjects.SourceKind(port.ObjectKind) is { } kind)
            {
                // Blackboard asset variables can cross composition boundaries. Local track and clip IDs cannot.
                var asset = document?.Assets.FirstOrDefault(a => a.Id == id && ComponentObjects.Accepts(port.ObjectKind, a));
                return field with
                {
                    AssetId = asset?.Id, AssetKind = asset?.Kind ?? kind,
                    AlternativeAssetKind = kind == AssetKind.Midi ? null :
                        asset?.Kind == AssetKind.Video ? kind : AssetKind.Video
                };
            }
            return port.ObjectKind switch
            {
                ComponentObjectKind.Image => resource with { AssetKind = AssetKind.Image },
                ComponentObjectKind.Video => resource with { AssetKind = AssetKind.Video },
                ComponentObjectKind.Texture => resource with { AssetKind = AssetKind.Image, AlternativeAssetKind = AssetKind.Video },
                ComponentObjectKind.Audio => resource with { AssetKind = AssetKind.Audio },
                ComponentObjectKind.Midi => resource with { AssetKind = AssetKind.Midi },
                ComponentObjectKind.Font => resource with { ProjectFont = true },
                _ => null
            };
        }
        var literal = ComponentValues.Read(component.Fields, port).Value;
        return port.Type switch
        {
            "String" => field with { Text = literal },
            "Boolean" => field with { Toggle = true, Value = literal == "true" ? 1 : 0 },
            "Enum" when port.Choices is { Length: > 0 } choices => field with
            {
                Value = Array.IndexOf(choices, literal), Choices = choices
            },
            _ => null
        };
    }
}
