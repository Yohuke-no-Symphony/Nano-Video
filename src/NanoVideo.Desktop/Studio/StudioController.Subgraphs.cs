using Avalonia;
using Avalonia.Controls;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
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
    private (GraphAsset[] Definitions, Guid Timeline, Guid? Root, Guid[] Path, NodeGraph Graph)? navigation;
    private static readonly GraphAsset emptyGraph = new(Guid.Empty, "", new([], []));
    private GraphAsset? CurrentDefinition => Definition(currentGraphId);
    internal NodeGraph CurrentGraph => GraphData;
    private GraphAsset GraphRoot => Definition(standalone) ?? emptyGraph;
    private bool IsPreset => CurrentDefinition is { } asset && GraphPresets.NameId(asset) is not null;

    // Graph edits replace the definitions array. Timeline clip edits keep it and the current instance path.
    private NodeGraph? NavigatedGraph => navigation is { } state && state.Definitions == Document.Graphs &&
        state.Timeline == navigationTimeline && state.Root == standalone && state.Path == instancePath ? state.Graph : null;

    private GraphAsset? Definition(Guid? id) => id is null ? null :
        Document.Graphs.FirstOrDefault(asset => asset.Id == id) ?? GraphPresets.All.FirstOrDefault(asset => asset.Id == id);

    private string ViewKey => $"{navigationTimeline:N}/{standalone:N}/{string.Join('/', instancePath)}";
    private event Action? GraphNavigated;

    private void InitializeSubgraphs()
    {
        Opened += () =>
        {
            navigation = null;
            standalone = currentGraphId = null;
            instancePath = [];
            graphViews.Clear();
            timelineGraphs.Clear();
            navigationTimeline = Document.TimelineId;
        };
        editor.Navigator.Navigate += path => NavigateGraph(standalone, path);
        editor.Canvas.EnterSubgraph += EnterSubgraph;
        editor.ExtractRequested += () => _ = RunAsync(() => CreateGraphAsync(true, editor.Canvas.Mode));
        assets.GraphInsertionError = id => CurrentDefinition is { } owner && !IsPreset
            ? Subgraphs.ReferenceError(owner, FindDefinition(id), Document.Graphs)
            : UiLanguage.Get("GraphOpenFromAssets");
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

    private NodeGraph RefreshNavigation()
    {
        var current = Definition(standalone);
        standalone = current?.Id;
        var root = current ?? emptyGraph;
        var graph = root.Graph;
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
            current = child;
            graph = child.Graph;
        }
        currentGraphId = current?.Id;
        var preset = current is not null && GraphPresets.NameId(current) is not null;
        editor.Navigator.Update(root, Document.Graphs, standalone.HasValue, instancePath);
        editor.IsEnabled = current is not null && !preset;
        editor.SetMode(current?.Kind ?? GraphKind.Subgraph);
        editor.Canvas.EditingChild = true;
        editor.Canvas.Graphs = current is { } owner && !preset
            ? Document.Graphs.Where(asset => !seen.Contains(asset.Id) &&
                Subgraphs.CanReference(owner, asset, Document.Graphs)).ToArray()
            : [];
        var resolved = Subgraphs.Refresh(graph, Document.Graphs);
        navigation = (Document.Graphs, navigationTimeline, standalone, instancePath, resolved);
        return preset ? GraphPresets.Localize(current!).Graph : resolved;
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

    internal void InsertSubgraph(Guid id, Point? position = null)
    {
        if (CurrentDefinition is null || IsPreset)
        {
            throw new InvalidDataException(UiLanguage.Get("GraphOpenFromAssets"));
        }
        var child = FindDefinition(id);
        Subgraphs.ValidateReferences(new([Subgraphs.Instance(child, 0, 0)], []), Document.Graphs, CurrentDefinition);
        Window.ShowPanel(WorkbenchPanel.Graph);
        editor.Canvas.AddNode("Subgraph", position, definition: child);
    }

    private async Task CreateGraphAsync(bool extract, GraphKind kind, Guid? componentId = null)
    {
        var label = extract ? UiLanguage.Get("ProjectGraph") : kind switch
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
        var title = extract ? UiLanguage.Get("GraphExtractTitle") : UiLanguage.Format("GraphNewTitle", label);
        var dialog = new NameDialog(title, $"{label} {index}", 360, intro: UiLanguage.Resource("GraphFileName"));
        var document = Document;
        if (await dialog.ShowDialog<bool>(Window))
        {
            if (componentId.HasValue && (Closing || Operations.IsEditingRestricted || !ReferenceEquals(document, Document)))
            {
                return;
            }
            if (extract)
            {
                ExtractSubgraph(dialog.Model.Text ?? "");
            }
            else
            {
                var graph = Locate(EffectGraphs.Create(kind, GraphName(dialog.Model.Text ?? "")));
                if (componentId.HasValue)
                {
                    var next = ScriptAssets.Normalize(Document with { Graphs = [.. Document.Graphs, graph] });
                    Edit(SetReference(next, componentId.Value, nameof(EffectInstance.GraphId), graph.Id));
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
