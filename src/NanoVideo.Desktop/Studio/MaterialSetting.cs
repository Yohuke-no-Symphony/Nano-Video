using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Rendering;

namespace NanoVideo.Desktop.Studio;

// Older files omit shader type names. Match stored component counts and resource kinds without changing material or composition formats.
internal readonly record struct MaterialSetting(string Name, MaterialSettingKind Kind, int? Components = null)
{
    public static MaterialSetting[] Saved(MaterialAsset shared, EffectInstance? effect, Func<string, bool>? graphInput = null)
    {
        if (effect is null)
        {
            return
            [
                .. shared.Values.Select(pair => new MaterialSetting(pair.Key, MaterialSettingKind.Value, pair.Value.Length)),
                .. shared.Textures.Keys.Select(key => new MaterialSetting(key, MaterialSettingKind.Texture)),
                .. shared.Samplers.Keys.Select(key => new MaterialSetting(key, MaterialSettingKind.Sampler)),
                .. shared.Curves.Keys.Select(key => new MaterialSetting(key, MaterialSettingKind.Curve)),
                .. shared.Gradients.Keys.Select(key => new MaterialSetting(key, MaterialSettingKind.Gradient))
            ];
        }
        var instance = effect.Material!;
        var values = instance.Values.Select(pair => new MaterialSetting(pair.Key, MaterialSettingKind.Value, pair.Value.Length))
            .Concat(effect.Parameters.Keys.Select(key => new MaterialSetting(key, MaterialSettingKind.Value, 1)))
            .Concat(effect.VectorParameters.Keys.Select(key => new MaterialSetting(key, MaterialSettingKind.Value, 2)))
            .Concat(effect.ExtendedParameters?.Select(p => new MaterialSetting(p.Key, MaterialSettingKind.Value, p.Value.Count)) ?? [])
            .Concat(effect.Curves.Select(c => new MaterialSetting(c.Property, MaterialSettingKind.Value, c.Channels)))
            .Concat(effect.Bakes.Select(pair => new MaterialSetting(pair.Key, MaterialSettingKind.Value,
                pair.Value.FirstOrDefault()?.Channels.Length))).Distinct().ToArray();
        bool IsMaterialValue(string key) => graphInput?.Invoke(key) != true;
        return
        [
            .. values.Where(value => IsMaterialValue(value.Name)),
            .. effect.Drivers.Keys.Where(IsMaterialValue).Except(values.Select(v => v.Name))
                .Select(key => new MaterialSetting(key, MaterialSettingKind.Value)),
            .. instance.Textures.Keys.Select(key => new MaterialSetting(key, MaterialSettingKind.Texture)),
            .. instance.Samplers?.Keys.Select(key => new MaterialSetting(key, MaterialSettingKind.Sampler)) ?? [],
            .. instance.Curves?.Keys.Select(key => new MaterialSetting(key, MaterialSettingKind.Curve)) ?? [],
            .. instance.Gradients?.Keys.Select(key => new MaterialSetting(key, MaterialSettingKind.Gradient)) ?? []
        ];
    }

    public bool Matches(ShaderProperty field) => Kind switch
    {
        MaterialSettingKind.Texture => field.IsTextureSlot,
        MaterialSettingKind.Sampler => field.Type == "SamplerState",
        MaterialSettingKind.Curve => field.Type == "Texture2D" && field.Widget == "curve",
        MaterialSettingKind.Gradient => field.Type == "Texture2D" && field.Widget == "gradient",
        _ => Components is { } count ? field.AcceptsValue(count) : field.IsNumeric
    };

    public bool Referenced(ProjectDocument document, Guid owner)
    {
        var address = new PropertyReference(owner, Name);
        foreach (var sequence in ProjectReferences.Sequences(document))
        {
            if (sequence.Parameters.Any(p => p.Address.Target == address) ||
                ProjectReferences.Drivers(sequence).Any(d => d.Source == address) ||
                ProjectReferences.Components(sequence).SelectMany(c => c.Music.Values).Any(d => d.Source == address))
            {
                return true;
            }
            foreach (var edit in sequence.Tracks.SelectMany(t => t.Clips).SelectMany(c => c.PropertyOverrides))
            {
                if (edit.Address.Target == address || (edit.Drivers ?? []).Concat(edit.EditedDrivers)
                    .Concat(edit.LocalDrivers).Any(d => d.Source == address))
                {
                    return true;
                }
            }
        }
        return false;
    }

    public MaterialAsset Change(MaterialAsset shared, string? target)
    {
        return Kind switch
        {
            MaterialSettingKind.Texture => shared with { Textures = Move(shared.Textures, target) },
            MaterialSettingKind.Sampler => shared with { Samplers = Move(shared.Samplers, target) },
            MaterialSettingKind.Curve => shared with { Curves = Move(shared.Curves, target) },
            MaterialSettingKind.Gradient => shared with { Gradients = Move(shared.Gradients, target) },
            _ => shared with { Values = Move(shared.Values, target) }
        };
    }

    public EffectInstance Change(EffectInstance effect, string? target)
    {
        var instance = effect.Material!;
        if (Kind != MaterialSettingKind.Value)
        {
            var updated = Kind switch
            {
                MaterialSettingKind.Texture => instance with { Textures = Move(instance.Textures, target) },
                MaterialSettingKind.Sampler => instance with { Samplers = MoveOptional(instance.Samplers, target) },
                MaterialSettingKind.Curve => instance with { Curves = MoveOptional(instance.Curves, target) },
                MaterialSettingKind.Gradient => instance with { Gradients = MoveOptional(instance.Gradients, target) },
                _ => throw new ArgumentOutOfRangeException(nameof(Kind))
            };
            return effect with { Material = updated };
        }
        var name = Name;
        var count = Components;
        var keys = effect.Curves.FirstOrDefault(c => c.Property == name);
        var moveCurve = keys is not null && count == keys.Channels;
        var moveValue = instance.Values.TryGetValue(name, out var value) && value.Length == count;
        var moveBake = effect.Bakes.TryGetValue(name, out var layers) && layers.FirstOrDefault()?.Channels.Length == count;
        // When dictionaries share a name, move drivers only with the active base value.
        var moveDrivers = layers is not null ? moveBake : keys is not null ? moveCurve :
            effect.VectorParameters.ContainsKey(name) ? count == 2 : effect.Parameters.ContainsKey(name) ? count == 1 :
            effect.ExtendedParameters?.TryGetValue(name, out var extended) == true ? count == extended.Count : moveValue || count is null;
        var bakes = moveBake ? Move(effect.Bakes, target) : effect.Bakes;
        if (moveBake && target is not null)
        {
            bakes[target] = PropertyBake.Copy([new(name, layers!)], _ => target)[target];
        }
        return effect with
        {
            Material = moveValue ? instance with { Values = Move(instance.Values, target) } : instance,
            Parameters = count == 1 ? Move(effect.Parameters, target) : effect.Parameters,
            VectorParameters = count == 2 ? Move(effect.VectorParameters, target) : effect.VectorParameters,
            ExtendedParameters = effect.ExtendedParameters?.GetValueOrDefault(name).Count == count
                ? MoveOptional(effect.ExtendedParameters, target) : effect.ExtendedParameters,
            Curves = !moveCurve ? effect.Curves : target is null ? effect.Curves.Where(c => c.Property != name).ToArray() :
                effect.Curves.Select(c => c.Property == name ? c with { Property = target } : c).ToArray(),
            Drivers = moveDrivers ? Move(effect.Drivers, target) : effect.Drivers,
            Bakes = bakes
        };
    }

    private Dictionary<string, T>? MoveOptional<T>(Dictionary<string, T>? source, string? target) =>
        source is not null && Move(source, target) is { Count: > 0 } kept ? kept : null;

    private Dictionary<string, T> Move<T>(Dictionary<string, T> source, string? target)
    {
        if (!source.TryGetValue(Name, out var value))
        {
            return source;
        }
        var copy = new Dictionary<string, T>(source);
        copy.Remove(Name);
        if (target is not null)
        {
            copy.Add(target, value);
        }
        return copy;
    }
}
