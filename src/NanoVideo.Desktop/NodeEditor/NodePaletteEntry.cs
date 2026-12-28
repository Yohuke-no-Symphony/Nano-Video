using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.NodeEditor;

internal sealed record NodePaletteEntry(string Title, string Icon, string? Kind, string? Operation, NodePaletteEntry[] Children)
{
    public ScriptAsset? Script { get; init; }
    public GraphAsset? Definition { get; init; }

    public static NodePaletteEntry ForProject(ScriptAsset[] scripts, GraphAsset[]? graphs = null, bool child = false)
    {
        var categories = Root.Children.ToList();
        if (child)
        {
            var index = categories.FindIndex(category => category.Title == "图层与输出");
            categories[index] = Section("图层", "Layers", "Transform", "Mask", "Blend");
            categories.Add(Category("图接口", "Graph", new("图输入", "Graph", "GraphInput", null, []),
                new("图输出", "Graph", "GraphOutput", null, [])));
        }
        if (graphs is { Length: > 0 })
        {
            categories.Add(Category("子图", "Graph", graphs.OrderBy(item => item.Name).Select(item =>
                new NodePaletteEntry(item.Name, "Graph", "Subgraph", null, []) { Definition = item }).ToArray()));
        }
        foreach (var script in scripts.Where(s => s.IsNode).OrderBy(s => s.MenuPath).ThenBy(s => s.Label))
        {
            var path = script.MenuPath?.Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            AddScript(categories, path is { Length: > 0 } ? path : ["工程脚本", script.Label], script);
        }
        return Root with { Children = categories.ToArray() };
    }

    private static void AddScript(List<NodePaletteEntry> entries, string[] path, ScriptAsset script)
    {
        if (path.Length == 1)
        {
            entries.Add(new(path[0], script.Kind == "Shader" ? "Shader" : "Code", script.Kind, null, [])
            {
                Script = script
            });
            return;
        }
        var index = entries.FindIndex(entry => entry.Kind is null && entry.Title == path[0]);
        if (index < 0)
        {
            index = entries.Count;
            entries.Add(Category(path[0], "Code"));
        }
        var children = entries[index].Children.ToList();
        AddScript(children, path[1..], script);
        entries[index] = entries[index] with { Children = children.ToArray() };
    }

    public static NodePaletteEntry Root { get; } = Category("节点库", "Library",
        Category("输入与分析", "Waveform",
            Section("素材", "Folder", "Audio", "Midi", "Image", "LayerProperties"),
            Section("分析", "Waveform", "Spectrum", "DualSpectrum", "SpectrumBand", "Waveform", "Energy")),
        Category("时间与数值", "Clock",
            Leaf("Time", "Clock"), Leaf("Number", "Properties"), Leaf("Map", "Graph"),
            Leaf("Chapter", "Timeline"), Leaf("Marker", "Timeline"),
            Leaf("Beat", "Clock"), Leaf("Oscillator", "Waveform"), Leaf("Pulse", "Timeline"),
            Operators("Math", "Properties"), Operators("Remap", "Timeline")),
        Category("逻辑与流程", "Graph",
            Operators("Compare", "Graph"),
            Section("条件分支", "Graph", "Branch", "LayerBranch"),
            Section("循环", "Loop", "LoopInput", "For")),
        Section("变量", "Edit", "SetVariable", "GetVariable"),
        Category("图形与特效", "Image",
            Section("频谱", "Waveform", "Bars", "Ring", "MirrorSpectrum"),
            Section("音符", "Midi", "Notes", "MarchBars", "Lanes"),
            Leaf("Stage", "Scenes"), Leaf("Particles", "Shader"), Leaf("Backdrop", "Image")),
        Section("图层与输出", "Layers", "Transform", "Mask", "Blend", "Output"),
        Section("脚本", "Code", "Code", "Draw", "Shader"));

    public IEnumerable<NodePaletteEntry> Search(string query)
    {
        foreach (var child in Children)
        {
            var match = child.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                || child.Kind?.Contains(query, StringComparison.OrdinalIgnoreCase) == true
                || child.Operation?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;
            if (child.Kind is null)
            {
                foreach (var item in child.Search(match ? "" : query))
                {
                    yield return item;
                }
            }
            else if (match)
            {
                yield return child;
            }
        }
    }

    private static NodePaletteEntry Section(string title, string icon, params string[] kinds) =>
        Category(title, icon, kinds.Select(kind => Leaf(kind, icon)).ToArray());

    private static NodePaletteEntry Operators(string kind, string icon) =>
        Category(NodeCatalog.Kinds[kind], icon, NodeInputs.Operations(kind).Select(pair =>
            new NodePaletteEntry(pair.Value, icon, kind, pair.Key, [])).ToArray());

    private static NodePaletteEntry Leaf(string kind, string icon) =>
        new(NodeCatalog.Kinds[kind], icon, kind, null, []);

    private static NodePaletteEntry Category(string title, string icon, params NodePaletteEntry[] entries) =>
        new(title, icon, null, null, entries);
}
