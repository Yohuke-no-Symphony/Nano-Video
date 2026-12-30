using Avalonia;
using Avalonia.Controls;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Timeline;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private readonly Dictionary<string, ((double Zoom, Vector Pan) View, Guid[] Selection)> graphViews = [];
    private readonly Dictionary<Guid, (Guid? Standalone, Guid[] Path)> timelineGraphs = [];
    private Guid navigationTimeline;
    private Guid? standalone;
    private Guid[] instancePath = [];
    private Guid? currentGraphId;
    private static readonly GraphAsset emptyGraph = new(Guid.Empty, "", new([], []));
    private GraphAsset? CurrentDefinition => Definition(currentGraphId);
    internal NodeGraph CurrentGraph => GraphData;
    private GraphAsset GraphRoot => Definition(standalone) ?? emptyGraph;
    private bool IsPreset => CurrentDefinition is { } asset && GraphPresets.NameId(asset) is not null;

    private GraphAsset? Definition(Guid? id) => id is null ? null :
        Document.Graphs.FirstOrDefault(asset => asset.Id == id) ?? GraphPresets.All.FirstOrDefault(asset => asset.Id == id);

    private string ViewKey => $"{navigationTimeline:N}/{standalone:N}/{string.Join('/', instancePath)}";
    private event Action? GraphNavigated;

    private void InitializeSubgraphs()
    {
        Opened += () =>
        {
            standalone = currentGraphId = null;
            instancePath = [];
            graphViews.Clear();
            timelineGraphs.Clear();
            navigationTimeline = Document.TimelineId;
        };
        editor.Navigator.Navigate += path => NavigateGraph(standalone, path);
        editor.Canvas.EnterSubgraph += EnterSubgraph;
        editor.NewGraph += extract => _ = RunAsync(() => CreateGraphAsync(extract, GraphModes.ChildKind(editor.Canvas.Mode)));
        editor.NewLayerEffect += () => _ = RunAsync(() => ShowLayerEffectAsync());
        editor.ShowInstances += () => _ = RunAsync(ShowLayerEffectInstancesAsync);
        editor.AllowPaste = pasted =>
        {
            try
            {
                if (CurrentDefinition is null || IsPreset || pasted.Nodes.Any(node => node.Kind == "Output"))
                {
                    throw new InvalidDataException(UiLanguage.Get("GraphPasteRequired"));
                }
                if (pasted.Nodes.FirstOrDefault(node => !GraphModes.Supports(CurrentDefinition.Kind, node.Kind)) is { } invalid)
                {
                    throw new InvalidDataException(UiLanguage.Format("GraphNodeNotSupported", NodeLabels.Title(invalid)));
                }
                foreach (var reader in pasted.Nodes.Where(node => node.Kind == "BlackboardRead"))
                {
                    if (!GraphBlackboard.Inputs(pasted).Concat(GraphBlackboard.Inputs(GraphData))
                        .Any(input => input.Id == reader.BlackboardInputId))
                    {
                        throw new InvalidDataException(UiLanguage.Format("GraphBlackboardMissingInput", reader.Label));
                    }
                }
                Subgraphs.ValidateReferences(pasted, Document.Graphs, CurrentDefinition);
                return true;
            }
            catch (InvalidDataException error)
            {
                _ = RunAsync(() => Task.FromException(error));
                return false;
            }
        };
    }

    private bool SwitchGraphContext()
    {
        if (navigationTimeline == Document.TimelineId)
        {
            return false;
        }
        RememberView();
        timelineGraphs[navigationTimeline] = (standalone, instancePath);
        navigationTimeline = Document.TimelineId;
        (standalone, instancePath) = timelineGraphs.TryGetValue(navigationTimeline, out var target)
            ? target : (null, Array.Empty<Guid>());
        return true;
    }

    private void RefreshNavigation()
    {
        if (Definition(standalone) is null)
        {
            standalone = null;
        }
        var root = GraphRoot;
        var graph = root.Graph;
        currentGraphId = standalone;
        HashSet<Guid> seen = [];
        if (standalone.HasValue)
        {
            seen.Add(standalone.Value);
        }
        for (var i = 0; i < instancePath.Length; i++)
        {
            var reference = graph.Nodes.FirstOrDefault(node => node.Id == instancePath[i] && node.Kind == "Subgraph");
            if (Document.Graphs.FirstOrDefault(item => item.Id == reference?.GraphId) is not { } child || !seen.Add(child.Id))
            {
                instancePath = instancePath[..i];
                break;
            }
            currentGraphId = child.Id;
            graph = child.Graph;
        }
        editor.Navigator.Update(root, Document.Graphs, standalone.HasValue, instancePath);
        editor.IsEnabled = currentGraphId.HasValue && !IsPreset;
        editor.SetMode(CurrentDefinition?.Kind ?? GraphKind.Subgraph);
        editor.Canvas.EditingChild = true;
        editor.Canvas.Graphs = Document.Graphs.Where(asset => asset.Kind == GraphModes.ChildKind(editor.Canvas.Mode) &&
            !seen.Contains(asset.Id) && CanReference(asset)).ToArray();
    }

    private bool CanReference(GraphAsset asset)
    {
        try
        {
            Subgraphs.ValidateReferences(new([Subgraphs.Instance(asset, 0, 0)], []), Document.Graphs, CurrentDefinition);
            return true;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    internal void OpenGraphFile(Guid id) => OpenGraphFile(id, fromTimeline: false);

    private void OpenGraphFile(Guid id, bool fromTimeline)
    {
        if (Definition(id) is null)
        {
            throw new InvalidDataException(UiLanguage.Get("GraphFileMissing"));
        }
        if (!fromTimeline)
        {
            ClearSequenceSelection();
        }
        NavigateGraph(id, [], restoreSelection: !fromTimeline);
    }

    internal void OpenSubgraph(Guid id) => OpenGraphFile(id);

    internal void EnterSubgraph(Guid referenceId)
    {
        var node = GraphData.Nodes.FirstOrDefault(node => node.Id == referenceId && node.Kind == "Subgraph");
        if (node is not null)
        {
            editor.SelectNode(referenceId);
            NavigateGraph(standalone, [.. instancePath, referenceId]);
        }
    }

    private void NavigateGraph(Guid? rootId, Guid[] path, bool restoreSelection = true)
    {
        RememberView();
        standalone = rootId;
        instancePath = path;
        RefreshGraph();
        RestoreView(restoreSelection);
        if (restoreSelection && selectedNode is null)
        {
            InspectOpenGraph();
        }
        GraphNavigated?.Invoke();
        Window.ShowPanel(WorkbenchPanel.Graph);
    }

    private bool InspectOpenGraph()
    {
        if (CurrentDefinition is not { } graph || !GraphModes.IsShader(graph.Kind) && graph.Kind != GraphKind.Vfx ||
            assets.Model.Find(graph.Id) is not { } row)
        {
            return false;
        }
        InspectProjectItems([row], false);
        return true;
    }

    private void RememberView() => graphViews[ViewKey] = (editor.Canvas.Viewport, editor.SelectedIds.ToArray());

    private void RestoreView(bool restoreSelection = true)
    {
        if (graphViews.TryGetValue(ViewKey, out var savedView))
        {
            editor.Canvas.Viewport = savedView.View;
            editor.RestoreSelection(restoreSelection ? savedView.Selection : []);
        }
        else
        {
            editor.ClearSelection();
            editor.Canvas.Fit();
        }
    }

    private GraphAsset FindDefinition(Guid id) => Document.Graphs.FirstOrDefault(item => item.Id == id)
        ?? throw new InvalidDataException(UiLanguage.Get("SubgraphFileMissing"));

    internal void InsertSubgraph(Guid id)
    {
        if (CurrentDefinition is null || IsPreset)
        {
            throw new InvalidDataException(UiLanguage.Get("GraphOpenFromAssets"));
        }
        var child = FindDefinition(id);
        if (child.Kind != GraphModes.ChildKind(CurrentDefinition.Kind))
        {
            throw new InvalidDataException(UiLanguage.Get("GraphInvalidInterface"));
        }
        Subgraphs.ValidateReferences(new([Subgraphs.Instance(child, 0, 0)], []), Document.Graphs, CurrentDefinition);
        Window.ShowPanel(WorkbenchPanel.Graph);
        editor.Canvas.AddNode("Subgraph", definition: child);
    }

    private async Task CreateGraphAsync(bool extract, GraphKind kind = GraphKind.Subgraph, Guid? componentId = null)
    {
        var label = kind switch
        {
            GraphKind.Generator => UiLanguage.Get("GraphGenerator"),
            GraphKind.Filter => UiLanguage.Get("GraphFilter"),
            GraphKind.Transition => UiLanguage.Get("GraphTransition"),
            GraphKind.Vfx => UiLanguage.Get("ComponentVisualEffect"),
            GraphKind.Property => UiLanguage.Get("ComponentPropertyGraph"),
            GraphKind.Script => UiLanguage.Get("ComponentScriptMachine"),
            GraphKind.Shader => UiLanguage.Get("ComponentShaderGraph"),
            GraphKind.ShaderSubgraph => UiLanguage.Get("ShaderSubgraph"),
            _ => UiLanguage.Get("GraphSubgraph")
        };
        var index = 1;
        while (Document.Graphs.Any(asset => asset.Name == $"{label} {index}"))
        {
            index++;
        }
        var name = new TextBox { Text = $"{label} {index}" };
        var actions = Row();
        var title = extract ? UiLanguage.Get("GraphExtractTitle") : UiLanguage.Format("GraphNewTitle", label);
        var dialog = Dialog(title, Column(Label(UiLanguage.Get("GraphFileName")), name, actions), 360);
        var accept = Button(UiLanguage.Get("Ok"), () => dialog.Close(true), true);
        accept.IsDefault = true;
        actions.Children.Add(accept);
        actions.Children.Add(Button(UiLanguage.Get("Cancel"), () => dialog.Close(false)));
        dialog.Opened += (_, _) =>
        {
            name.Focus();
            name.SelectAll();
        };
        if (await dialog.ShowDialog<bool>(Window))
        {
            if (extract)
            {
                ExtractSubgraph(name.Text ?? "");
            }
            else
            {
                var graph = Locate(EffectGraphs.Create(kind, GraphName(name.Text ?? "")));
                if (componentId.HasValue)
                {
                    var next = ScriptAssets.Normalize(Document with { Graphs = [.. Document.Graphs, graph] });
                    Edit(next with { Sequence = ClipComponents.BindGraph(next.Sequence, componentId.Value, graph) });
                    OpenGraphFile(graph.Id);
                }
                else
                {
                    AddGraph(graph);
                }
            }
            if (File is not null)
            {
                await SaveAsync();
            }
        }
    }

    private string GraphName(string value)
    {
        var name = value.Trim();
        if (name.EndsWith(".nvgraph", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^8].Trim();
        }
        if (name.Length == 0 || name.EndsWith('.') || name.Any(c => char.IsControl(c) || "\\/:*?\"<>|".Contains(c)))
        {
            throw new InvalidDataException(UiLanguage.Get("GraphInvalidName"));
        }
        if (Document.Graphs.Any(g => g.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidDataException(UiLanguage.Get("GraphNameTaken"));
        }
        return name;
    }

    private GraphAsset Locate(GraphAsset asset)
    {
        var folder = assets.Model.CurrentFolder;
        var relative = TimelineFiles.RelativeName(AssetFolders.RelativePath(Document, folder), asset.Name, ".nvgraph");
        return asset with { Path = relative };
    }

    private void AddGraph(GraphAsset asset)
    {
        Edit(ScriptAssets.Normalize(Document with { Graphs = [.. Document.Graphs, asset] }));
        OpenGraphFile(asset.Id);
    }

    internal void CreateSubgraph(string name) => AddGraph(Locate(Subgraphs.Create(GraphName(name))));

    internal ProjectDocument DuplicateGraph(ProjectDocument document, Guid id, out Guid copyId)
    {
        var source = document.Graphs.FirstOrDefault(g => g.Id == id) ?? GraphPresets.All.FirstOrDefault(g => g.Id == id)
            ?? throw new InvalidDataException(UiLanguage.Get("GraphFileMissing"));
        var title = GraphPresets.NameId(source) is { } titleId ? UiLanguage.Get(titleId) : source.Name;
        var name = UiLanguage.Format("ProjectCopyName", title);
        for (var index = 2; document.Graphs.Any(g => g.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); index++)
        {
            name = UiLanguage.Format("GraphCopyNumber", title, index);
        }
        var copy = Locate(EffectGraphs.Copy(source, name));
        copyId = copy.Id;
        return ScriptAssets.Normalize(document with { Graphs = [.. document.Graphs, copy] });
    }

    internal async Task<Guid?> CopyGraphAsync(Guid id)
    {
        Edit(DuplicateGraph(Document, id, out var copy));
        OpenGraphFile(copy);
        if (File is not null)
        {
            await SaveAsync();
        }
        return copy;
    }

    internal void ExtractSubgraph(string name)
    {
        var (asset, parent, instance) = SubgraphExtraction.Extract(GraphData, editor.SelectedIds, GraphName(name), editor.Canvas.Mode);
        Edit(WithGraph(parent, Document with { Graphs = [.. Document.Graphs, Locate(asset)] }));
        editor.SelectNode(instance.Id);
    }

    private ProjectDocument WithGraph(NodeGraph graph, ProjectDocument? project = null)
    {
        var document = project ?? Document;
        if (CurrentDefinition is not { } edited || IsPreset)
        {
            throw new InvalidDataException(UiLanguage.Get("GraphOpenEditable"));
        }
        return GraphEdits.Replace(document, edited.Id, graph);
    }
}
