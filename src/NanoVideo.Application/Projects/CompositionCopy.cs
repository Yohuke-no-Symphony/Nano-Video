using NanoVideo.Application.Library;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

internal static class CompositionCopy
{
    internal static ProjectDocument Duplicate(ProjectDocument document, TimelineSequence source, bool preserveIds,
        out TimelineSequence result, string? reservedName = null)
    {
        CompositionGraph.Validate(document);
        var normalized = ScriptAssets.Normalize(document);
        var children = ProjectReferences.Children(normalized, source);
        var graphs = ProjectReferences.Definitions(normalized, children.Select(t => t.Sequence).Prepend(source));
        var package = normalized with
        {
            Graph = null, Graphs = graphs,
            Scripts = ProjectReferences.Scripts(normalized, graphs.SelectMany(g => g.Graph.Nodes),
                children.Select(t => t.Sequence).Prepend(source))
        };
        var definitions = new GroupInstantiation(package, normalized.Assets.ToDictionary(a => a.Id, a => a.Id));
        definitions.Register(source, preserveIds);
        var combined = definitions.CopyChildren(normalized, children, reservedName);
        result = definitions.CopySequence(source, preserveIds);
        return definitions.Instantiate(combined, null, independent: true);
    }
}
