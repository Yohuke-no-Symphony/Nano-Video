using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Library;

internal static class BuiltinLibrary
{
    private const string PREFIX = "Builtin.";

    public static string? NameId(string name) =>
        name.StartsWith(PREFIX, StringComparison.Ordinal) ? name[PREFIX.Length..] : null;

    public static ProjectDocument Template(ProjectDocument document)
    {
        var timelines = document.Timelines.Select(timeline => timeline with
        {
            Name = LanguageCatalog.Get(timeline.Name),
            Path = TimelineFiles.RelativeName("Assets", LanguageCatalog.Get(timeline.Name), ".nvtimeline"),
            Sequence = timeline.Sequence with
            {
                Tracks = timeline.Sequence.Tracks.Select(track => track with
                {
                    Name = LanguageCatalog.Get(track.Name),
                    Clips = track.Clips.Select(LocalizeClip).ToArray()
                }).ToArray()
            }
        }).ToArray();
        var graphs = document.Graphs.Select(asset => asset with
        {
            Name = LanguageCatalog.Get(asset.Name),
            Path = TimelineFiles.RelativeName("Assets", LanguageCatalog.Get(asset.Name), ".nvgraph"),
            Graph = Graph(asset.Graph)
        }).ToArray();
        return TimelineFiles.Activate(document with
        {
            Name = LanguageCatalog.Get(document.Name), Timelines = timelines, Graphs = graphs
        }, document.TimelineId);
    }

    private static Clip LocalizeClip(Clip clip)
    {
        var named = clip with { Name = LanguageCatalog.Get(clip.Name) };
        return clip.Text is { } text
            ? named with { Text = text with { Content = LanguageCatalog.Get(text.Content) } }
            : named;
    }

    public static NodeGraph Graph(NodeGraph graph) => graph with
    {
        Nodes = graph.Nodes.Select(Node).ToArray()
    };

    private static VisualNode Node(VisualNode node)
    {
        var settings = new Dictionary<string, string>(node.Settings);
        if (settings.TryGetValue("Name", out var nameId))
        {
            settings["Name"] = LanguageCatalog.Get(nameId);
        }
        // Keep the catalog defaults so changing languages later still updates built-in sockets.
        var label = node.Label == "NodeKind" + node.Kind || node.Label == "NodeTime"
            ? LanguageCatalog.DefaultText(node.Label) : LanguageCatalog.Get(node.Label);
        return node with
        {
            Label = label,
            GroupName = node.GroupName is { } group ? LanguageCatalog.Get(group) : null,
            Settings = settings,
            Ports = node.Ports.Select(port => port with
            {
                Name = node.Kind is "GraphInput" or "GraphOutput" ? label
                    : port.Type == "Vector2" ? LanguageCatalog.Packs[0].Strings.GetValueOrDefault(port.Name, port.Name)
                    : LanguageCatalog.DefaultText(port.Name)
            }).ToArray()
        };
    }
}
