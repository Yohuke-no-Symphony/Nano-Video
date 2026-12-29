using System.Text.Json;
using System.Text.Json.Serialization;

namespace NanoVideo.Core.Projects;

public sealed record MaterialAsset(Guid Id, Guid ShaderId) : IJsonOnDeserialized
{
    public MaterialPass[] Passes { get; init; } = [];
    public Dictionary<string, float[]> Values { get; init; } = [];
    public Dictionary<string, Guid> Textures { get; init; } = [];
    public Dictionary<string, string> Samplers { get; init; } = [];
    public Dictionary<string, uint[]> Gradients { get; init; } = [];
    public Dictionary<string, Keyframe[]> Curves { get; init; } = [];
    public string[] Keywords { get; init; } = [];
    public int? RenderQueue { get; init; }
    public double Opacity { get; init; } = 1;
    public BlendMode Blend { get; init; }

    public bool IsEnabled(MaterialPass pass) => pass.Enabled &&
        (string.IsNullOrEmpty(pass.EnabledBy) || Keywords.Contains(pass.EnabledBy));

    public MaterialPass[] Stages() => Passes.Length == 0 ? [new(ShaderId)] : Passes;

    public IEnumerable<Guid> ActiveShaders() => Stages().Where(IsEnabled).Select(pass => pass.ShaderId == Guid.Empty ? ShaderId : pass.ShaderId);

    void IJsonOnDeserialized.OnDeserialized()
    {
        if (Passes is null || Passes.Any(p => p is null || p.Inputs is null || p.PixelEntry is null) ||
            Values is null || Values.Values.Any(v => v is null) || Textures is null ||
            Samplers is null || Samplers.Values.Any(s => s is null) ||
            Gradients is null || Gradients.Values.Any(v => v is null) ||
            Curves is null || Curves.Values.Any(keys => keys is null || keys.Any(k => k is null)) ||
            Keywords is null || Keywords.Any(k => k is null) || !Enum.IsDefined(Blend))
        {
            throw new JsonException(nameof(MaterialAsset));
        }
    }
}
