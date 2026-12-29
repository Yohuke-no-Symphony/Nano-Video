using System.Text.Json;
using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.ScriptProjects;

internal sealed record ShaderVariant(Guid MaterialId, Guid ShaderId, string Pixel, string? Vertex, string? Compute, string Keywords)
{
    internal static ShaderVariant[] Collect(ProjectResource[] resources)
    {
        List<ShaderVariant> variants = [];
        foreach (var resource in resources.Where(r => !r.Missing && r.Extension == ".nvmat").OrderBy(r => r.Id))
        {
            try
            {
                if (JsonSerializer.Deserialize<MaterialAsset>(resource.Source) is not { } asset)
                {
                    continue;
                }
                var keywords = JsonSerializer.Serialize(asset.Keywords);
                foreach (var pass in asset.Stages().Where(asset.IsEnabled))
                {
                    var id = pass.ShaderId == Guid.Empty ? asset.ShaderId : pass.ShaderId;
                    variants.Add(new(resource.Id, id, pass.PixelEntry, pass.VertexEntry, pass.ComputeEntry, keywords));
                }
            }
            catch (JsonException)
            {
                // The asset inspector owns malformed JSON diagnostics.
            }
        }
        return variants.Distinct().ToArray();
    }
}
