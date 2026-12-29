using NanoVideo.Core.Projects;
using NanoVideo.Rendering;

namespace NanoVideo.Desktop.Studio;

internal static class MaterialEdits
{
    public static EffectInstance Duplicate(EffectInstance effect)
    {
        var id = Guid.NewGuid();
        var material = effect.Material!;
        return effect with
        {
            Id = id,
            Material = material with
            {
                Values = material.Values.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray()),
                Textures = new(material.Textures)
            },
            Parameters = new(effect.Parameters),
            VectorParameters = new(effect.VectorParameters),
            Drivers = PropertyDriver.Remap(effect.Drivers, new Dictionary<Guid, Guid> { [effect.Id] = id })
        };
    }

    public static MaterialAsset Resolve(MaterialAsset shared, EffectInstance effect, MaterialProgram? program = null)
    {
        var instance = effect.Material!;
        var values = new Dictionary<string, float[]>(shared.Values);
        var textures = new Dictionary<string, Guid>(shared.Textures);
        foreach (var (key, value) in instance.Values)
        {
            if (program?.AcceptsValue(key, value.Length) != false)
            {
                values[key] = value;
            }
        }
        foreach (var (key, value) in effect.Parameters)
        {
            if (program?.AcceptsValue(key, 1) != false)
            {
                values[key] = [(float)value];
            }
        }
        foreach (var (key, value) in effect.VectorParameters)
        {
            if (program?.AcceptsValue(key, 2) != false)
            {
                values[key] = [(float)value.X, (float)value.Y];
            }
        }
        foreach (var (key, value) in instance.Textures)
        {
            textures[key] = value;
        }
        return shared with { Values = values, Textures = textures };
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
        return name is null
            ? material.Values.Count + material.Textures.Count + effect.Parameters.Count + effect.VectorParameters.Count > 0
            : material.Values.ContainsKey(name) || material.Textures.ContainsKey(name) ||
                effect.Parameters.ContainsKey(name) || effect.VectorParameters.ContainsKey(name);
    }

    public static EffectInstance FollowShared(EffectInstance effect, string? name = null)
    {
        var material = effect.Material!;
        // Curves are evaluated after manual values and have an independent lifetime.
        return effect with
        {
            Material = material with { Values = Without(material.Values, name), Textures = Without(material.Textures, name) },
            Parameters = Without(effect.Parameters, name),
            VectorParameters = Without(effect.VectorParameters, name)
        };
    }

    public static EffectInstance Override(EffectInstance effect, ShaderProperty property, MaterialAsset updated)
    {
        var name = property.Name;
        var clean = FollowShared(effect, name);
        var instance = clean.Material!;
        if (property.Type == "Texture2D")
        {
            return updated.Textures.TryGetValue(name, out var id)
                ? clean with { Material = instance with { Textures = new(instance.Textures) { [name] = id } } }
                : clean;
        }
        return clean with { Material = instance with { Values = new(instance.Values) { [name] = updated.Values[name] } } };
    }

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
