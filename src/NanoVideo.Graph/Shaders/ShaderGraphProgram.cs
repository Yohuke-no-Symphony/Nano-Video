using NanoVideo.Core.Projects;

namespace NanoVideo.Graph;

/// <summary>Compilation result shared by the editor and playback pipeline. Generated entry points exist only in memory.</summary>
public sealed record ShaderGraphProgram(MaterialAsset Material, IReadOnlyDictionary<Guid, string> Sources,
    IReadOnlyDictionary<string, Guid> Uniforms)
{
    public MaterialAsset Bind(MaterialAsset asset)
    {
        if (asset.ShaderId != Material.Id || asset.Passes.Length != 0)
        {
            throw new InvalidDataException($"ShaderGraph {Material.Id:N} / Material {asset.Id:N}");
        }
        var textures = new Dictionary<string, Guid>(Material.Textures);
        foreach (var (name, id) in asset.Textures)
        {
            textures[name] = id;
        }
        return asset with { Passes = Material.Passes, Textures = textures };
    }
}
