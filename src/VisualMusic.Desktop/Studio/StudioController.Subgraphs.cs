using Avalonia;
using Avalonia.Controls;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Graph;
using VisualMusic.Core.Projects;
using VisualMusic.Desktop.Workbench;
using VisualMusic.Graph;
using static VisualMusic.Desktop.Studio.StudioUi;

namespace VisualMusic.Desktop.Studio;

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
    private bool IsPreset => currentGraphId is { } id && TransitionPresets.All.Any(g => g.Id == id);

    private GraphAsset? Definition(Guid? id) => id is null ? null :
        Document.Graphs.FirstOrDefault(asset => asset.Id == id) ?? TransitionPresets.All.FirstOrDefault(asset => asset.Id == id);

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
        editor.NewGraph += extract => _ = RunAsync(() => CreateGraphAsync(extract));
        editor.AllowPaste = pasted =>
        {
            try
            {
                if (CurrentDefinition is null || IsPreset || pasted.Nodes.Any(node => node.Kind == "Output"))
                {
                    throw new InvalidDataException("请在可编辑的图文件中粘贴有效的节点。");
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
        editor.Canvas.EditingChild = true;
        editor.Canvas.Graphs = Document.Graphs.Where(asset => asset.Kind == GraphKind.Subgraph && !seen.Contains(asset.Id) && CanReference(asset)).ToArray();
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

    internal void OpenGraphFile(Guid id)
    {
        if (Definition(id) is null)
        {
            throw new InvalidDataException("图文件不存在。");
        }
        ClearSequenceSelection();
        NavigateGraph(id, []);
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

    private void NavigateGraph(Guid? rootId, Guid[] path)
    {
        RememberView();
        standalone = rootId;
        instancePath = path;
        RefreshGraph();
        RestoreView();
        GraphNavigated?.Invoke();
        Window.ShowPanel(WorkbenchPanel.Graph);
    }

    private void RememberView() => graphViews[ViewKey] = (editor.Canvas.Viewport, editor.SelectedIds.ToArray());

    private void RestoreView()
    {
        if (graphViews.TryGetValue(ViewKey, out var savedView))
        {
            editor.Canvas.Viewport = savedView.View;
            editor.RestoreSelection(savedView.Selection);
        }
        else
        {
            editor.ClearSelection();
            editor.Canvas.Fit();
        }
    }

    private GraphAsset FindDefinition(Guid id) => Document.Graphs.FirstOrDefault(item => item.Id == id)
        ?? throw new InvalidDataException("子图文件不存在。");

    internal void InsertSubgraph(Guid id)
    {
        if (CurrentDefinition is null || IsPreset)
        {
            throw new InvalidDataException("请先从素材库打开一个可编辑的特效图或子图。");
        }
        var child = FindDefinition(id);
        Subgraphs.ValidateReferences(new([Subgraphs.Instance(child, 0, 0)], []), Document.Graphs, CurrentDefinition);
        Window.ShowPanel(WorkbenchPanel.Graph);
        editor.Canvas.AddNode("Subgraph", definition: child);
    }

    private async Task CreateGraphAsync(bool extract, GraphKind kind = GraphKind.Subgraph)
    {
        var label = kind switch
        {
            GraphKind.Generator => "生成特效",
            GraphKind.Filter => "处理特效",
            GraphKind.Transition => "转场",
            _ => "子图"
        };
        var index = 1;
        while (Document.Graphs.Any(asset => asset.Name == $"{label} {index}"))
        {
            index++;
        }
        var name = new TextBox { Text = $"{label} {index}" };
        var actions = Row();
        var dialog = Dialog(extract ? "将选区提取为子图" : "新建" + label, Column(Label("文件名"), name, actions), 360);
        var accept = Button("确定", () => dialog.Close(true), true);
        accept.IsDefault = true;
        actions.Children.Add(accept);
        actions.Children.Add(Button("取消", () => dialog.Close(false)));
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
                AddGraph(graph);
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
        if (name.EndsWith(".vmgraph", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^8].Trim();
        }
        if (name.Length == 0 || name.EndsWith('.') || name.Any(c => char.IsControl(c) || "\\/:*?\"<>|".Contains(c)))
        {
            throw new InvalidDataException("请输入有效的图文件名。");
        }
        if (Document.Graphs.Any(g => g.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidDataException("已有同名图，请换一个名称。");
        }
        return name;
    }

    private GraphAsset Locate(GraphAsset asset)
    {
        var selected = asset.Kind == GraphKind.Subgraph ? assets.Model.InGraphs : assets.Model.InEffects;
        var folder = selected ? assets.Model.CurrentFolder : AssetFolders.DefaultRoot(asset.Kind);
        var relative = TimelineFiles.RelativeName(AssetFolders.RelativePath(Document, folder), asset.Name, ".vmgraph");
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
        var source = document.Graphs.FirstOrDefault(g => g.Id == id) ?? TransitionPresets.All.FirstOrDefault(g => g.Id == id)
            ?? throw new InvalidDataException("图文件不存在。");
        var name = source.Name + " 副本";
        for (var index = 2; document.Graphs.Any(g => g.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); index++)
        {
            name = $"{source.Name} 副本 {index}";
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
        var (asset, parent, instance) = SubgraphExtraction.Extract(GraphData, editor.SelectedIds, GraphName(name));
        Edit(WithGraph(parent, Document with { Graphs = [.. Document.Graphs, Locate(asset)] }));
        editor.SelectNode(instance.Id);
    }

    private ProjectDocument WithGraph(NodeGraph graph, ProjectDocument? project = null)
    {
        var document = project ?? Document;
        if (CurrentDefinition is not { } edited || IsPreset)
        {
            throw new InvalidDataException("请先打开可编辑的图文件。");
        }
        var updated = edited with { Graph = graph };
        var graphs = document.Graphs.Select(item => item.Id == edited.Id ? updated : item).ToArray();
        if (Subgraphs.Ports(edited).SequenceEqual(Subgraphs.Ports(updated)))
        {
            return document with { Graphs = graphs };
        }

        // 接口 ID 由图输入/输出节点决定。同步所有引用的端口描述，实例自己的设置和连线原样保留。
        NodeGraph Refresh(NodeGraph item) => Subgraphs.Refresh(item, graphs);
        return document with
        {
            Graphs = graphs.Select(item => item with { Graph = Refresh(item.Graph) }).ToArray()
        };
    }
}
