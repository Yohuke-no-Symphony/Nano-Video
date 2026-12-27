using VisualMusic.Core.Projects;
using VisualMusic.Graph;

namespace VisualMusic.Desktop.NodeEditor;

internal sealed record NodePaletteEntry(string Title, string Icon, string? Kind, string? Operation, NodePaletteEntry[] Children)
{
    public ScriptAsset? Script { get; init; }

    public static NodePaletteEntry ForProject(ScriptAsset[] scripts)
    {
        if (scripts.Length == 0)
        {
            return Root;
        }
        var items = scripts.OrderBy(item => item.Label).Select(item =>
            new NodePaletteEntry(item.Label, item.Kind == "Shader" ? "Shader" : "Code", item.Kind, null, [])
            {
                Script = item
            });
        return Root with { Children = [.. Root.Children, Category("工程脚本", "Code", items.ToArray())] };
    }

    public static NodePaletteEntry Root { get; } = Category("节点库", "Library",
        Category("输入与分析", "Waveform",
            Section("素材", "Folder", "Audio", "Midi", "Image"),
            Section("分析", "Waveform", "Spectrum", "DualSpectrum", "Waveform", "Energy")),
        Category("时间与数值", "Clock",
            Leaf("Time", "Clock"), Leaf("Number", "Properties"), Leaf("Map", "Graph"),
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
