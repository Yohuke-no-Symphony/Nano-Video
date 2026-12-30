using Avalonia;
using Avalonia.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private void InitializeAssetDrops()
    {
        SequenceEditor.IsCurrentAsset = row => assets.Model.Find(row.Id) == row;
        SequenceEditor.CanDropComponent = (row, target) =>
            assets.Model.Find(row.Id) == row && assets.IsComponent(row.Id) && CanEditOwner(target);
        var canvas = editor.Canvas;
        canvas.AddHandler(DragDrop.DragOverEvent, ProjectDrop);
        canvas.AddHandler(DragDrop.DropEvent, ProjectDrop);

        void ProjectDrop(object? sender, DragEventArgs e)
        {
            var rows = AssetTreeView.DraggedRows(e);
            if (rows.Length == 0)
            {
                return;
            }
            e.Handled = true;
            e.DragEffects = DragDropEffects.None;
            // The project may refresh during a drag. Reject stale objects from another window even when their GUID matches.
            if (CurrentDefinition is null || IsPreset || rows is not [{ Missing: false } row] ||
                assets.Model.Find(row.Id) != row ||
                !(row.CanInsert && row.Script || row.Type == "Material" ||
                    row.Graph && canvas.Graphs.Any(graph => graph.Id == row.Id)))
            {
                return;
            }
            e.DragEffects = DragDropEffects.Copy;
            if (e.RoutedEvent != DragDrop.DropEvent)
            {
                return;
            }
            var offset = (e.GetPosition(canvas) - canvas.ToScreen(default)) / canvas.Zoom;
            var position = new Point(offset.X, offset.Y);
            _ = RunAsync(() =>
            {
                if (row.Graph)
                {
                    InsertSubgraph(row.Id, position);
                }
                else if (row.Resource is { Extension: ".nvmat" } material)
                {
                    InsertMaterial(material, position);
                }
                else
                {
                    InsertScript(row.Id, position);
                }
                return Task.CompletedTask;
            });
        }
    }

    private void InsertMaterial(ProjectResource item, Point? position = null)
    {
        var graph = GraphData;
        var x = position?.X ?? graph.Nodes.Select(n => n.X).DefaultIfEmpty(-180).Max() + 260;
        var y = position?.Y ?? 120;
        var load = NodeCatalog.Create("LoadMaterial", x, y) with { MaterialId = item.Id, Label = item.Name };
        var apply = NodeCatalog.Create("ApplyMaterial", x + 260, y);
        ChangeGraph(graph with
        {
            Nodes = [.. graph.Nodes, load, apply],
            Connections = [.. graph.Connections, new(load.Id, "material", apply.Id, "material")]
        });
        Window.ShowPanel(WorkbenchPanel.Graph);
        editor.SelectNode(load.Id);
        if (!position.HasValue)
        {
            editor.Canvas.Fit();
        }
    }

    private void DropComponent(Guid scriptId, TimelineSelection target)
    {
        if (CanEditOwner(target) && assets.IsComponent(scriptId) && EditableScript(scriptId) is { Missing: false })
        {
            SequenceEditor.Select(target);
            AttachComponent(scriptId, target);
        }
    }
}
