using NanoVideo.Core.Projects;

namespace NanoVideo.Graph;

/// <summary>可由编辑器和播放管线共同使用的编译结果。生成的入口只存在于内存中。</summary>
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
