using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class AssetTreePerformanceTests(ITestOutputHelper output)
{
    [AvaloniaTheory]
    [InlineData(false, 16, false)]
    [InlineData(true, 16, false)]
    [InlineData(true, 64, false)]
    [InlineData(true, 64, true)]
    public void ScrollingReusesRowVisualsAndUpdatesTheirBindings(bool columns, int size, bool folders)
    {
        var view = new AssetTreeView();
        var indices = Enumerable.Range(0, 200);
        view.Model.SetContext(ProjectDocument.CreateDefault("Scroll") with
        {
            Folders = folders ? indices.Select(i =>
                new AssetFolder(Guid.NewGuid(), AssetFolders.Root, $"Folder-{i:D3}")).ToArray() : [],
            Resources = folders ? [] : indices.Select(i => new ProjectResource(Guid.NewGuid(), $"Assets/Item-{i:D3}.txt")
            {
                Missing = i % 3 == 0
            }).ToArray()
        }, null);
        view.Model.TwoColumns = columns;
        view.Model.ThumbnailSize = size;
        var list = folders ? view.Folders : view.Tree;
        var window = new Window { Width = 480, Height = 400, Content = view };
        try
        {
            window.Show();
            var scroll = list.GetVisualDescendants().OfType<ScrollViewer>().Single();
            var titles = new Dictionary<Control, (AssetTreeRow Row, TextBlock Title)>();
            var reused = false;
            foreach (var page in new[] { 0, 1, 2, 3, 0 })
            {
                scroll.Offset = new(0, page * scroll.Viewport.Height);
                window.UpdateLayout();
                foreach (var container in list.GetRealizedContainers())
                {
                    var row = Assert.IsType<AssetTreeRow>(container.DataContext);
                    Assert.Same(list.Items[list.IndexFromContainer(container)], row);
                    var title = Assert.Single(container.GetVisualDescendants().OfType<TextBlock>());
                    Assert.Equal(row.DisplayName, title.Text);
                    Assert.Equal(row.HasWarning, title.Classes.Contains("missing"));
                    if (!titles.TryAdd(container, (row, title)))
                    {
                        var previous = titles[container];
                        Assert.Same(previous.Title, title);
                        reused |= previous.Row != row;
                    }
                }
            }
            Assert.True(reused);
            view.Model.SetContext(ProjectDocument.CreateDefault("Empty"), null);
            window.UpdateLayout();
            Assert.DoesNotContain(titles.Keys, cell => !cell.IsVisible && cell.DataContext is AssetTreeRow);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void IndexedRefreshAllocationScalesAtMostLinearlyWithFolderCount()
    {
        var resources = Enumerable.Range(0, 128)
            .Select(i => new ProjectResource(Guid.NewGuid(), $"Assets/Item-{i}.txt")).ToArray();
        long Allocated(int count)
        {
            var document = ProjectDocument.CreateDefault("Refresh") with
            {
                Folders = Enumerable.Range(0, count)
                    .Select(i => new AssetFolder(Guid.NewGuid(), AssetFolders.Root, $"Folder-{i}")).ToArray(),
                Resources = resources
            };
            var model = new AssetTreeViewModel { OpeningIndex = AssetTreeIndex.Create(document, (_, _, _) => { }) };
            model.SetContext(document, null);
            var before = GC.GetAllocatedBytesForCurrentThread();
            model.SetContext(document, null);
            var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(resources.Length, model.Visible.Count(row => row.Resource is not null));
            output.WriteLine($"SetContext, {count} folders, {resources.Length} resources: {bytes} bytes");
            return bytes;
        }

        var small = Allocated(24);
        var large = Allocated(96);
        Assert.True(large <= small * 4, $"Quadrupling folder count raised allocations from {small} to {large} bytes.");
    }

    [AvaloniaFact]
    public void ExactPathsAndSelectionSurviveMovingAResourceAfterIndexedOpen()
    {
        var shared = new AssetFolder(Guid.NewGuid(), AssetFolders.Root, "Shared");
        var icons = new AssetFolder(Guid.NewGuid(), shared.Id, "Icons");
        var resource = new ProjectResource(Guid.NewGuid(), "Assets/Shared/Icons/Color.txt");
        var mismatched = new ProjectResource(Guid.NewGuid(), "Assets/shared/Icons/Lower.txt");
        var missing = new ProjectResource(Guid.NewGuid(), "Assets/Absent/Missing.txt") { Missing = true };
        var timeline = new TimelineDocument(Guid.NewGuid(), "Cut", "Assets/Shared/Icons/Cut.nvtimeline", 320, 180, new(30));
        var graph = new GraphAsset(Guid.NewGuid(), "Tint", new([], [])) { Path = "Assets/Shared/Icons/Tint.nvgraph" };
        var document = ProjectDocument.CreateDefault("Index") with
        {
            Folders = [icons, shared], Resources = [resource, mismatched, missing],
            Timelines = [timeline], TimelineId = timeline.Id, TimelineName = timeline.Name, Graphs = [graph]
        };
        var file = new ProjectFile(Path.GetFullPath("Index.nvproj"), document);
        var model = new AssetTreeViewModel { OpeningIndex = AssetTreeIndex.Create(document, (_, _, _) => { }) };
        model.SetContext(document, file);
        Assert.Equal(Path.Combine(file.DirectoryPath, "Assets/Shared/Icons"), model.Find(icons.Id)!.FilePath);
        Assert.Equal(icons.Id, model.Find(timeline.Id)!.ParentId);
        Assert.Equal(icons.Id, model.Find(graph.Id)!.ParentId);
        Assert.Equal(AssetFolders.Root, model.Find(mismatched.Id)!.ParentId);
        Assert.Equal(AssetFolders.Root, model.Find(missing.Id)!.ParentId);
        model.SelectResource(resource.Id);
        var previous = model.Selected!;
        Assert.Equal(icons.Id, previous.ParentId);
        model.EditRequested += updated => model.SetContext(updated, file with { Document = updated });
        Assert.True(model.CanMove(previous, shared.Id));
        model.Move(previous, shared.Id);
        var current = model.Find(resource.Id)!;
        Assert.NotSame(previous, current);
        Assert.Same(current, model.Selected);
        Assert.Equal(shared.Id, current.ParentId);
        Assert.Equal("Assets/Shared/Color.txt", model.Describe(resource.Id)!.Path);
        Assert.Equal(Path.Combine(file.DirectoryPath, "Assets", "Shared", "Color.txt"), current.FilePath);
        model.Search = "path:Shared/Color";
        Assert.Contains(current, model.Visible);
        Assert.DoesNotContain(previous, model.Visible);
    }
}
