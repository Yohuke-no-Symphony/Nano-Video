using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.NodeEditor;

internal sealed record NodePaletteEntry(string Title, string Icon, string? Kind, string? Operation, NodePaletteEntry[] Children)
{
    public bool IsCategory => Kind is null;
    public ScriptAsset? Script { get; init; }
    public GraphAsset? Definition { get; init; }

    public static NodePaletteEntry ForProject(ScriptAsset[] scripts, GraphAsset[]? graphs = null, bool child = false,
        GraphKind mode = GraphKind.Subgraph, ShaderGraphStage? stage = null)
    {
        var root = WithModes(child, mode);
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
        var legal = mode == GraphKind.Shader && stage is { } selected ? ShaderGraphs.ForStage(selected) : null;
        NodePaletteEntry[] Filter(IEnumerable<NodePaletteEntry> nodes)
        {
            List<NodePaletteEntry> visible = [];
            foreach (var node in nodes)
            {
                if (node.Kind is { } kind)
                {
                    if (GraphModes.Supports(mode, kind) && (legal is null ||
                        kind is "GraphInput" or "BlackboardRead" or "Subgraph" || legal.Contains(kind) ||
                        kind == "GraphOutput" && stage == ShaderGraphStage.Subgraph))
                    {
                        visible.Add(node);
                    }
                }
                else if (Filter(node.Children) is { Length: > 0 } children)
                {
                    visible.Add(node with { Children = children });
                }
            }
            return [.. visible];
        }
        return root with { Children = Filter(categories) };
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

    public static NodePaletteEntry Root => WithModes(false, null);

    private static NodePaletteEntry WithModes(bool child, GraphKind? mode)
    {
        var root = CreateRoot(child);
        var categories = root.Children.ToList();
        if (mode is null or GraphKind.Vfx)
        {
            categories.InsertRange(0,
            [
                Section("GraphVfxSource", "Effect", "VfxPoint", "VfxRectangle", "VfxCircle", "VfxTextOutline", "VfxImageMask"),
                Section("GraphVfxSpawn", "Clock", "VfxBeat", "VfxNote", "VfxMarker", "VfxEmit", "VfxInitialize"),
                Section("GraphVfxSimulate", "Curve", "VfxParticle", "VfxField", "VfxMotion", "VfxCollision"),
                Section("GraphVfxOutput", "Image", "VfxTrail", "VfxColor", "VfxDraw")
            ]);
        }
        if (mode is null or GraphKind.Shader or GraphKind.ShaderSubgraph)
        {
            categories.InsertRange(0,
            [
                Section("ShaderGraphStages", "Shader", "ShaderVertex", "ShaderPixel", "ShaderCompute", "ShaderComputeBuffer"),
                Section("ShaderGraphTextures", "Image", "ShaderTexture", "ShaderTextureB", "ShaderSample", "ShaderHistory"),
                Section("ShaderGraphBuffers", "Graph", "ShaderBufferHistory", "ShaderBufferRead", "ShaderIndex"),
                Section("ShaderGraphCoordinates", "Screen", "ShaderPosition", "ShaderUV", "ShaderTime", "ShaderResolution"),
                Section("NodeTextTimingGroup", "Clock", "ShaderTextTiming", "ShaderTextCue", "ShaderTextCueMap",
                    "ShaderTextCueProgress", "ShaderTextCueEvent", "ShaderTextCueRange"),
                Section("ShaderGraphValues", "Properties", "ShaderVector3", "ShaderVector4", "ShaderPackColor", "ShaderSplit",
                    "ShaderAdd", "ShaderMultiply", "ShaderLerp", "ShaderOffset", "ShaderScale", "ShaderFunction")
            ]);
        }
        if (mode is not (GraphKind.Vfx or GraphKind.Shader or GraphKind.ShaderSubgraph))
        {
            categories.Insert(0, Section("LogicChannels", "Properties", [.. LogicGraphs.Channels]));
        }
        if (mode is null or GraphKind.Script)
        {
            categories.Insert(0, Section("ScriptSignals", "Timeline", [.. LogicGraphs.Events]));
        }
        return root with { Children = [.. categories] };
    }

    private static NodePaletteEntry CreateRoot(bool child) => Category("NodePalette", "Library",
        Category("NodeInputsAndAnalysis", "Waveform",
            Category("Assets", "Folder", Leaf("Audio", "Audio"), Leaf("Midi", "Midi"),
                Leaf("Image", "Image"), Leaf("LayerProperties", "Properties")),
            Section("NodeAnalysis", "Waveform", "Spectrum", "DualSpectrum", "SpectrumBand", "Waveform", "Energy")),
        Category("NodeTimeAndValues", "Clock",
            Leaf("Time", "Clock"), Leaf("Number", "Properties"), Leaf("Map", "Graph"),
            Leaf("CombineVector2", "Properties"), Leaf("SplitVector2", "Properties"),
            Leaf("Chapter", "Chapter"), Leaf("Marker", "Marker"),
            Section("NodeTextTimingGroup", "Clock", "TextTiming", "TextCue", "TextCueMap",
                "TextCueProgress", "TextCueEvent", "TextCueRange"),
            Leaf("Beat", "Clock"), Leaf("Oscillator", "Waveform"), Leaf("Pulse", "Timeline"),
            Operators("Math", "Properties"), Operators("Remap", "Timeline")),
        Category("NodeLogicAndFlow", "Graph",
            Operators("Compare", "Graph"),
            Section("NodeBranches", "Graph", "Branch", "LayerBranch"),
            Section("NodeLoops", "Loop", "LoopInput", "For")),
        Section("NodeVariables", "Edit", "SetVariable", "GetVariable"),
        Category("NodeGraphicsAndEffects", "Image",
            Section("NodeSpectrum", "Waveform", ["Bars", .. MusicVisual.Kinds("NodeSpectrum")]),
            Section("NodeNotes", "Midi", ["NoteGroups", "Notes", .. MusicVisual.Kinds("NodeNotes")]),
            Leaf(MusicVisual.Stage.Kind, MusicVisual.Stage.Category), Leaf("Particles", "Shader"), Leaf("Backdrop", "Image")),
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
