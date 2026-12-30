using NanoVideo.Core.Projects;
using NanoVideo.Rendering;

namespace NanoVideo.Desktop.Studio;

internal sealed class MaterialParameterSet
{
    public MaterialParameterSet(MaterialAsset shared, MaterialProgram program, EffectInstance? effect,
        Func<string, bool>? graphInput = null)
    {
        Saved = MaterialSetting.Saved(shared, effect, graphInput);
        var byName = program.Properties.ToDictionary(p => p.Name);
        Editable = program.Properties.Where(p => p.Widget != "hide" && graphInput?.Invoke(p.Name) != true &&
            (!p.IsTextureSlot || program.UsesTexture(p.Name))).ToArray();
        Unmatched = Saved.Where(s => !byName.TryGetValue(s.Name, out var field) || !s.Matches(field)).ToArray();
        Reserved = Unmatched.Select(s => s.Name).ToHashSet();
        Overrides = effect is null ? [] : Editable.Select(p => p.Name)
            .Where(name => !Reserved.Contains(name) && MaterialEdits.HasOverride(effect, name)).ToHashSet();
    }

    public MaterialSetting[] Saved { get; }
    public ShaderProperty[] Editable { get; }
    public MaterialSetting[] Unmatched { get; }
    public HashSet<string> Reserved { get; }
    public HashSet<string> Overrides { get; }
}
