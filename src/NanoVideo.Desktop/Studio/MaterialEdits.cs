using NanoVideo.Core.Projects;
using NanoVideo.Rendering;

namespace NanoVideo.Desktop.Studio;

internal static class MaterialEdits
{
    public static EffectInstance Duplicate(EffectInstance effect)
    {
        var id = Guid.NewGuid();
        return effect with
        {
            Id = id,
            Material = effect.Material!.Copy(),
            Parameters = new(effect.Parameters),
            VectorParameters = new(effect.VectorParameters),
            ExtendedParameters = effect.ExtendedParameters is null ? null : new(effect.ExtendedParameters),
            Curves = effect.Curves.Select(c => c with { Keys = [.. c.Keys] }).ToArray(),
            Bakes = PropertyBake.Copy(effect.Bakes),
            Drivers = PropertyDriver.Remap(effect.Drivers, new Dictionary<Guid, Guid> { [effect.Id] = id })
        };
    }

    public static MaterialAsset Resolve(MaterialAsset shared, EffectInstance effect, MaterialProgram? program = null)
    {
        var instance = effect.Material!;
        var values = new Dictionary<string, float[]>(shared.Values);
        foreach (var (key, value) in instance.Values)
        {
            if (program?.AcceptsValue(key, value.Length) != false)
            {
                values[key] = value;
            }
        }
        foreach (var (key, value) in effect.Parameters)
        {
            if (program?.AcceptsNumeric(key, 1) != false)
            {
                values[key] = [(float)value];
            }
        }
        foreach (var (key, value) in effect.VectorParameters)
        {
            if (program?.AcceptsNumeric(key, 2) != false)
            {
                values[key] = [(float)value.X, (float)value.Y];
            }
        }
        foreach (var (key, value) in effect.ExtendedParameters ?? [])
        {
            if (program?.AcceptsNumeric(key, value.Count) != false)
            {
                values[key] = value.ToFloats();
            }
        }
        return shared with
        {
            Values = values, Textures = Merge(shared.Textures, instance.Textures),
            Samplers = Merge(shared.Samplers, instance.Samplers),
            Gradients = Merge(shared.Gradients, instance.Gradients),
            Curves = Merge(shared.Curves, instance.Curves)
        };
    }

    private static Dictionary<string, T> Merge<T>(Dictionary<string, T> shared, Dictionary<string, T>? local)
    {
        if (local is not { Count: > 0 })
        {
            return shared;
        }
        var result = new Dictionary<string, T>(shared);
        foreach (var (key, value) in local)
        {
            result[key] = value;
        }
        return result;
    }

    public static bool HasValue(MaterialAsset asset, ShaderProperty property) => property.Type switch
    {
        "Texture2D" => property.IsTextureSlot && asset.Textures.ContainsKey(property.Name) ||
            property.Widget == "gradient" && asset.Gradients.ContainsKey(property.Name) ||
            property.Widget == "curve" && asset.Curves.ContainsKey(property.Name),
        "SamplerState" => asset.Samplers.ContainsKey(property.Name),
        _ => asset.Values.TryGetValue(property.Name, out var value) && property.AcceptsValue(value.Length)
    };

    public static MaterialAsset RestoreDefault(MaterialAsset asset, ShaderProperty property)
    {
        var name = property.Name;
        return property.Type switch
        {
            "Texture2D" => asset with
            {
                Textures = property.IsTextureSlot ? Without(asset.Textures, name) : asset.Textures,
                Gradients = property.Widget == "gradient" ? Without(asset.Gradients, name) : asset.Gradients,
                Curves = property.Widget == "curve" ? Without(asset.Curves, name) : asset.Curves
            },
            "SamplerState" => asset with { Samplers = Without(asset.Samplers, name) },
            _ => asset with { Values = Without(asset.Values, name) }
        };
    }

    public static bool HasOverride(EffectInstance effect, string? name = null)
    {
        var material = effect.Material!;
        bool Has<T>(Dictionary<string, T>? entries) =>
            entries is { Count: > 0 } && (name is null || entries.ContainsKey(name));
        return Has(material.Values) || Has(material.Textures) || Has(material.Gradients) || Has(material.Curves) ||
            Has(material.Samplers) || Has(effect.Parameters) || Has(effect.VectorParameters) || Has(effect.ExtendedParameters);
    }

    public static EffectInstance FollowShared(EffectInstance effect, string? name = null)
    {
        var material = effect.Material!;
        // Restore MaterialInstance.Curves shader lookup tables separately from EffectInstance.Curves timeline animation.
        return effect with
        {
            Material = material with
            {
                Values = Without(material.Values, name), Textures = Without(material.Textures, name),
                Samplers = WithoutOptional(material.Samplers, name), Gradients = WithoutOptional(material.Gradients, name),
                Curves = WithoutOptional(material.Curves, name)
            },
            Parameters = Without(effect.Parameters, name),
            VectorParameters = Without(effect.VectorParameters, name),
            ExtendedParameters = WithoutOptional(effect.ExtendedParameters, name)
        };
    }

    public static EffectInstance Override(EffectInstance effect, ShaderProperty property, MaterialAsset updated)
    {
        var name = property.Name;
        var clean = FollowShared(effect, name);
        var instance = clean.Material!;
        var changed = property switch
        {
            { Type: "Texture2D", Widget: "gradient" } when updated.Gradients.TryGetValue(name, out var colors) =>
                instance with { Gradients = new(instance.Gradients ?? []) { [name] = [.. colors] } },
            { Type: "Texture2D", Widget: "curve" } when updated.Curves.TryGetValue(name, out var keys) =>
                instance with { Curves = new(instance.Curves ?? []) { [name] = [.. keys] } },
            { Type: "SamplerState" } when updated.Samplers.TryGetValue(name, out var mode) =>
                instance with { Samplers = new(instance.Samplers ?? []) { [name] = mode } },
            { IsTextureSlot: true } when updated.Textures.TryGetValue(name, out var id) =>
                instance with { Textures = new(instance.Textures) { [name] = id } },
            { Type: "Texture2D" or "SamplerState" } => instance,
            _ => instance with { Values = new(instance.Values) { [name] = [.. updated.Values[name]] } }
        };
        return clean with { Material = changed };
    }

    private static Dictionary<string, T>? WithoutOptional<T>(Dictionary<string, T>? source, string? name) =>
        source is not null && Without(source, name) is { Count: > 0 } kept ? kept : null;

    private static Dictionary<string, T> Without<T>(Dictionary<string, T> source, string? name)
    {
        if (name is null)
        {
            return [];
        }
        if (!source.ContainsKey(name))
        {
            return source;
        }
        var result = new Dictionary<string, T>(source);
        result.Remove(name);
        return result;
    }
}
