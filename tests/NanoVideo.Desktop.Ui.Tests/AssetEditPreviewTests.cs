using System.Collections.Concurrent;
using System.Text.Json;
using Avalonia.Headless.XUnit;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Tasks;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Pipeline;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class AssetEditPreviewTests
{
    [AvaloniaFact]
    public async Task OrganizingUnusedFilesKeepsPlaybackAndUpdatesTheDiskIndexInBackground()
    {
        var clip = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 3) { Text = new("Title") };
        var track = new Track(Guid.NewGuid(), "Title", TrackKind.Standard) { Clips = [clip] };
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Helper", "public class Helper {}", [])
        {
            Path = "Assets/Helper.cs"
        };
        await using var app = new McpStudioFixture(new("Library", 320, 180, new(30))
        {
            Sequence = new() { Tracks = [track] }, Scripts = [script]
        }, trustFixture: true);
        var studio = app.Studio;
        var window = studio.Window;
        var token = TestContext.Current.CancellationToken;
        await app.Host.Tasks.DrainAsync(token);
        var panels = window.Workbench.Tools.ToDictionary(tool => tool.Panel);
        var tree = Assert.IsType<AssetTreeView>(panels[WorkbenchPanel.Assets].Body.Content).Model;
        var timeline = Assert.IsType<TimelinePanel>(panels[WorkbenchPanel.Timeline].Body.Content);
        var play = Assert.IsType<PlaybackViewModel>(timeline.DataContext);
        var pipeline = Assert.IsType<FramePipeline>(play.Editor.Pipeline);
        play.Editor.Seek(1);
        var tasks = Assert.IsType<TaskCenterViewModel>(window.AssetProgress.DataContext);
        var jobs = new ConcurrentDictionary<Guid, string>();
        var overlays = new List<string>();
        tasks.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(tasks.RefreshTask) && tasks.RefreshTask is { } task)
            {
                overlays.Add(task.Name);
            }
        };
        app.Host.Tasks.Changed += (_, _) =>
        {
            foreach (var job in app.Host.Tasks.GetSnapshots().Where(job => !job.IsFinished))
            {
                jobs.TryAdd(job.Id, job.Name);
            }
        };

        tree.CreateFolder(AssetFolders.Root, "Drafts");
        var folder = Assert.Single(studio.Document.Folders).Id;
        await app.Host.Tasks.DrainAsync(token);
        Assert.True(File.Exists(Record(folder)));
        await Command("Undo");
        Assert.False(File.Exists(Record(folder)));
        await Command("Redo");
        var data = studio.CreateDataAsset("Draft", DataAssetDocument.From(new { Value = 1 }, "Draft"));
        await app.Host.Tasks.DrainAsync(token);
        tree.Rename(tree.Find(data)!, "Renamed.nvasset");
        tree.Move(tree.Find(data)!, tree.Find(data)!.ParentId == folder ? AssetFolders.Root : folder);
        await app.Host.Tasks.DrainAsync(token);
        var path = tree.Find(data)!.FilePath!;
        Assert.True(File.Exists(path + ".meta"));
        Assert.True(File.Exists(Record(data)));
        tree.Remove(tree.Find(data)!);
        await app.Host.Tasks.DrainAsync(token);
        Assert.False(File.Exists(path));
        Assert.False(File.Exists(path + ".meta"));
        Assert.False(File.Exists(Record(data)));
        tree.Remove(tree.Find(folder)!);
        await app.Host.Tasks.DrainAsync(token);
        await studio.ResourceCommandAsync("NewMaterial", null);
        await app.Host.Tasks.DrainAsync(token);
        tree.Remove(tree.Find(Assert.Single(studio.Document.Resources, r => r.Extension == ".nvmat").Id)!);
        await app.Host.Tasks.DrainAsync(token);
        await studio.InspectAssetsAsync();
        Assert.DoesNotContain("Tasks.Preview", jobs.Values);
        Assert.DoesNotContain("Tasks.PrepareProject", jobs.Values);
        Assert.Empty(overlays);
        Assert.Same(pipeline, play.Editor.Pipeline);
        Assert.True(play.CanPlay);
        Assert.Equal(1, play.Editor.Now);

        string Record(Guid id) => Path.Combine(studio.File!.DirectoryPath, "Caches", "AssetDatabase", $"{id:N}.json");

        async Task Command(string id)
        {
            var command = window.Commands.Single(item => item.Id == id).Command;
            await Assert.IsAssignableFrom<IAsyncRelayCommand>(command).ExecuteAsync(null);
            await app.Host.Tasks.DrainAsync(token);
        }
    }

    [AvaloniaFact]
    public async Task NewStyleRequiresFreshResourcesOnceBoundToText()
    {
        var clip = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 3) { Text = new("Title") };
        var track = new Track(Guid.NewGuid(), "Title", TrackKind.Standard) { Clips = [clip] };
        await using var app = new McpStudioFixture(new("Styles", 320, 180, new(30))
        {
            Sequence = new() { Tracks = [track] }
        });
        var studio = app.Studio;
        var token = TestContext.Current.CancellationToken;
        await app.Host.Tasks.DrainAsync(token);
        var timeline = Assert.IsType<TimelinePanel>(studio.Window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Timeline).Body.Content);
        var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
        var pipeline = Assert.IsType<FramePipeline>(editor.Pipeline);
        await studio.ResourceCommandAsync("NewStyle", null);
        await app.Host.Tasks.DrainAsync(token);
        Assert.Same(pipeline, editor.Pipeline);
        var id = Assert.Single(studio.Document.Resources, r => r.Extension == ".nvstyle").Id;
        editor.ChangeText(clip.Id, "Edited");
        await app.Host.Tasks.DrainAsync(token);
        Assert.Same(pipeline, editor.Pipeline);
        studio.Edit(studio.Document with
        {
            Sequence = studio.Document.Sequence with
            {
                Tracks = [track with { Clips = [clip with { Text = new("Edited") { StyleId = id } }] }]
            }
        });
        await app.Host.Tasks.DrainAsync(token);
        Assert.NotSame(pipeline, Assert.IsType<FramePipeline>(editor.Pipeline));
    }

    [AvaloniaFact]
    public async Task LibraryEditsRespectNestedReferencesAndCompilerInputs()
    {
        var style = Guid.NewGuid();
        var resource = new ProjectResource(style, "Assets/Label.nvstyle", JsonSerializer.Serialize(new TextStyleAsset(style, new())));
        var text = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 3) { Text = new("Title") { StyleId = style } };
        var track = new Track(Guid.NewGuid(), "Title", TrackKind.Standard) { Clips = [text] };
        var child = new TimelineDocument(Guid.NewGuid(), "Nested", "Assets/Nested.nvtimeline", 320, 180, new(30))
        {
            Sequence = new() { Tracks = [track] }
        };
        var instance = new Clip(Guid.NewGuid(), "Nested", ClipKind.Composition, 0, 3) { CompositionId = child.Id };
        var document = new ProjectDocument("Root", 320, 180, new(30))
        {
            TimelineId = Guid.NewGuid(), TimelineName = "Root", Timelines = [child], Resources = [resource],
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Layer", TrackKind.Standard) { Clips = [instance] }] }
        };
        using var pipeline = await FramePipeline.LoadAsync(new("Root.nvproj", document), TestContext.Current.CancellationToken);
        Assert.True(pipeline.CanKeepPreview(AssetFolders.Create(document, AssetFolders.Root, "Empty")));
        Assert.False(pipeline.CanKeepPreview(document with { Resources = [resource with { Missing = true }] }));
        Assert.False(pipeline.CanKeepPreview(document with { Resources = [resource, new(Guid.NewGuid(), "Assets/Shader.hlsli")] }));
        var graph = new GraphAsset(Guid.NewGuid(), "Unused", new([], []));
        Assert.True(pipeline.CanKeepPreview(document with { Graphs = [graph] }));
        Assert.True(pipeline.TryUpdateVisuals(document, draft: true));
        Assert.False(pipeline.CanKeepPreview(document));
    }

    [Fact]
    public void RigDependenciesFollowTheResourceRevisionEvenWhenItsIdIsUnchanged()
    {
        var id = Guid.NewGuid();
        var first = new RigPose(id, Guid.NewGuid(), []);
        var second = first with { RigId = Guid.NewGuid() };
        var resource = new ProjectResource(id, "Assets/Pose.nvpose", JsonSerializer.Serialize(first));
        var document = ProjectDocument.CreateDefault("Poses") with { Resources = [resource] };
        var edited = document with { Resources = [resource with { Source = JsonSerializer.Serialize(second) }] };
        Assert.Equal(first.RigId, Assert.Single(ResourceReferences.Dependencies(document, id)));
        Assert.Equal(second.RigId, Assert.Single(ResourceReferences.Dependencies(edited, id)));
        Assert.Equal(first.RigId, Assert.Single(ResourceReferences.Dependencies(document, id)));
    }
}
