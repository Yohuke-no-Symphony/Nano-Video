using NanoVideo.Core.Assets;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Library;

public sealed record AssetPackageReference(Guid Id, string Path, string Kind, GraphKind? GraphKind = null,
    string? ScriptKind = null)
{
    public AssetPackagePort[] Ports { get; init; } = [];

    internal static AssetPackageReference Describe(ProjectDocument document, Guid id, string path, string kind)
    {
        if (kind == "Graph")
        {
            var graph = document.Graphs.Single(item => item.Id == id);
            return new(id, path, kind, graph.Kind)
            {
                Ports = graph.Graph.Nodes.Where(node => node.Kind == "GraphInput")
                    .Select(node => new AssetPackagePort(node.Id.ToString("N"), node.Ports.FirstOrDefault()?.Type ?? "", false))
                    .Concat((graph.Definition?.Ports ?? []).Select(port =>
                        new AssetPackagePort(port.Id.ToString("N"), port.Kind.ToString(), false))).ToArray()
            };
        }
        if (kind is "Script" or "Shader")
        {
            var script = document.Scripts.Single(item => item.Id == id);
            return new(id, path, kind, ScriptKind: script.Kind)
            {
                Ports = script.Ports.Select(port => new AssetPackagePort(port.Id, port.Type, port.IsOutput)).ToArray()
            };
        }
        return new(id, path, kind);
    }

    internal bool CanReplace(AssetPackageReference required) =>
        Kind == required.Kind && GraphKind == required.GraphKind && ScriptKind == required.ScriptKind &&
        (!required.MatchExtension || System.IO.Path.GetExtension(Path)
            .Equals(System.IO.Path.GetExtension(required.Path), StringComparison.OrdinalIgnoreCase)) &&
        !required.Ports.Except(Ports).Any();

    private bool MatchExtension => Kind == nameof(AssetType.DataAsset) ||
        Path.EndsWith(".nvrig", StringComparison.OrdinalIgnoreCase);

    public bool Accepts(ProjectDocument target, Guid id) =>
        MatchExtension
            ? target.Resources.Any(item => item.Id == id && item.Extension.Equals(System.IO.Path.GetExtension(Path),
                StringComparison.OrdinalIgnoreCase))
            : Describe(target, id, Path, Kind).CanReplace(this);
}
