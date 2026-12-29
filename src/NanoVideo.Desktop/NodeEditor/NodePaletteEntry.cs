using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.NodeEditor;

internal sealed record NodePaletteEntry(string Title, string Icon, string? Kind, string? Operation, NodePaletteEntry[] Children)
{
    public ScriptAsset? Script { get; init; }
    public GraphAsset? Definition { get; init; }

    public static NodePaletteEntry ForProject(ScriptAsset[] scripts, GraphAsset[]? graphs = null, bool child = false)
    {
        var root = CreateRoot(child);
        var categories = root.Children.ToList();
        if (child)
        {
            categories.Add(Section("GraphInterface", "Graph", "GraphInput", "GraphOutput"));
        }
        if (graphs is { Length: > 0 })
        {
            categories.Add(Category("AssetSubgraphs", "Graph", graphs.OrderBy(item => item.Name).Select(item =>
                new NodePaletteEntry(item.Name, "Graph", "Subgraph", null, []) { Definition = item }).ToArray()));
        }
        foreach (var script in scripts.Where(s => s.IsNode).OrderBy(s => s.MenuPath).ThenBy(s => s.Label))
        {
            var path = script.MenuPath?.Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            AddScript(categories, path is { Length: > 0 } ? path : [UiLanguage.Get("NodeProjectScripts"), script.Label], script);
        }
        return root with { Children = categories.ToArray() };
    }

    private static void AddScript(List<NodePaletteEntry> entries, string[] path, ScriptAsset script)
    {
        if (path.Length == 1)
        {
            var icon = script.Kind is "Shader" or "Draw" ? script.Kind : "Code";
            entries.Add(new(path[0], icon, script.Kind, null, [])
            {
                Script = script
            });
            return;
        }
        var index = entries.FindIndex(entry => entry.Kind is null && entry.Title == path[0]);
        if (index < 0)
        {
            index = entries.Count;
            entries.Add(new(path[0], "Code", null, null, []));
        }
        var children = entries[index].Children.ToList();
        AddScript(children, path[1..], script);
        entries[index] = entries[index] with { Children = children.ToArray() };
    }

    public static NodePaletteEntry Root => CreateRoot(false);

    private static NodePaletteEntry CreateRoot(bool child) => Category("NodePalette", "Library",
        Category("NodeInputsAndAnalysis", "Waveform",
            Category("Assets", "Folder", Leaf("Audio", "Audio"), Leaf("Midi", "Midi"),
                Leaf("Image", "Image"), Leaf("LayerProperties", "Properties")),
            Section("NodeAnalysis", "Waveform", "Spectrum", "DualSpectrum", "SpectrumBand", "Waveform", "Energy")),
        Category("NodeTimeAndValues", "Clock",
            Leaf("Time", "Clock"), Leaf("Number", "Properties"), Leaf("Map", "Graph"),
            Leaf("CombineVector2", "Properties"), Leaf("SplitVector2", "Properties"),
            Leaf("Chapter", "Chapter"), Leaf("Marker", "Marker"),
            Leaf("Beat", "Clock"), Leaf("Oscillator", "Waveform"), Leaf("Pulse", "Timeline"),
            Operators("Math", "Properties"), Operators("Remap", "Timeline")),
        Category("NodeLogicAndFlow", "Graph",
            Operators("Compare", "Graph"),
            Section("NodeBranches", "Graph", "Branch", "LayerBranch"),
            Section("NodeLoops", "Loop", "LoopInput", "For")),
        Section("NodeVariables", "Edit", "SetVariable", "GetVariable"),
        Category("NodeGraphicsAndEffects", "Image",
            Section("NodeSpectrum", "Waveform", "Bars", "Ring", "MirrorSpectrum"),
            Section("NodeNotes", "Midi", "NoteGroups", "Notes", "GroupedBars", "Lanes"),
            Leaf("Stage", "Scenes"), Leaf("Particles", "Shader"), Leaf("Backdrop", "Image")),
        child ? Section("SequenceLayer", "Layers", "Transform", "Mask", "Blend")
            : Section("NodeLayersAndOutput", "Layers", "Transform", "Mask", "Blend", "Output"),
        Section("ProjectMaterial", "Effect", "LoadMaterial", "SetMaterialFloat", "SetMaterialVector", "ApplyMaterial"),
        Category("AssetScripts", "Code", Leaf("Code", "Code"), Leaf("Draw", "Draw"), Leaf("Shader", "Shader")));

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

    private static NodePaletteEntry Section(string titleId, string icon, params string[] kinds) =>
        Category(titleId, icon, kinds.Select(kind => Leaf(kind, icon)).ToArray());

    private static NodePaletteEntry Operators(string kind, string icon) =>
        Category(NodeLabels.KindId(kind), icon, NodeInputs.Operations(kind).Keys.Select(key =>
            new NodePaletteEntry(UiLanguage.Get(NodeLabels.OperationId(kind, key)), key, kind, key, [])).ToArray());

    private static NodePaletteEntry Leaf(string kind, string icon) =>
        new(UiLanguage.Get(NodeLabels.KindId(kind)), icon, kind, null, []);

    private static NodePaletteEntry Category(string titleId, string icon, params NodePaletteEntry[] entries) =>
        new(UiLanguage.Get(titleId), icon, null, null, entries);
}
