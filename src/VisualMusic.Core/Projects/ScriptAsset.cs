using VisualMusic.Core.Graph;

namespace VisualMusic.Core.Projects;

public sealed record ScriptAsset(Guid Id, string Kind, string Label, string Source, NodePort[] Ports)
{
    public VisualNode AsNode() => new(Id, Kind, Label, 0, 0) { ScriptId = Id, Source = Source, Ports = [.. Ports] };
}
