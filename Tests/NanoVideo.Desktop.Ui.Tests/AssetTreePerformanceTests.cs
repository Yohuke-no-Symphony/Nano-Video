using Avalonia.Headless.XUnit;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class AssetTreePerformanceTests(ITestOutputHelper output)
{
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
