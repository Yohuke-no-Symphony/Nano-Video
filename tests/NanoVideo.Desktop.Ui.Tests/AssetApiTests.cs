using System.Text;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Automation;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Scripting;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class AssetApiTests
{
    private static AssetTreeView Tree(McpStudioFixture app) => Assert.IsType<AssetTreeView>(
        app.Studio.Window.Workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Assets).Body.Content);

    [AvaloniaFact]
    public async Task SdkReadsAndPingsTheSelectedProjectWithoutChangingSelectionOrHistory()
    {
        var a = new ProjectResource(Guid.NewGuid(), "Assets/First.hlsli", """{"title":"天空"}""");
        var b = new ProjectResource(Guid.NewGuid(), "Assets/Second.hlsli", "float b;");
        var c = new ProjectResource(Guid.NewGuid(), "Assets/Third.hlsli", "float c;");
        await using var app = new McpStudioFixture(ProjectDocument.CreateDefault("MCP") with { Resources = [a, b, c] });
        await app.ConnectClientAsync();
        var tree = Tree(app);
        var revision = app.Studio.Revision;
        var criteria = new { kind = "shaderInclude", query = "t:Include ext:hlsli -Third", limit = 1 };
        var first = await app.InvokeAsync("list_assets", criteria);
        var cursor = first.GetProperty("nextCursor").GetString();
        Assert.Equal(a.Id, first.GetProperty("assets")[0].GetProperty("assetId").GetGuid());
        var second = await app.InvokeAsync("list_assets", new { criteria.kind, criteria.query, criteria.limit, cursor });
        Assert.Equal(b.Id, second.GetProperty("assets")[0].GetProperty("assetId").GetGuid());
        var invalid = await Assert.ThrowsAsync<McpFailure>(() => app.InvokeAsync("list_assets", new { query = "Third", cursor }));
        Assert.Equal("stale_cursor", invalid.Code);
        var json = await app.InvokeAsync("read_asset", new { path = a.Path, format = "json" });
        Assert.Equal("天空", json.GetProperty("json").GetProperty("title").GetString());
        var response = await app.InvokeAsync("read_asset", new { assetId = a.Id, format = "base64", count = 5 });
        var offset = response.GetProperty("nextOffset").GetInt64();
        var version = response.GetProperty("version").GetString();
        var remaining = await app.InvokeAsync("read_asset", new { assetId = a.Id, format = "base64", offset, version });
        byte[] bytes = [.. response.GetProperty("data").GetBytesFromBase64(), .. remaining.GetProperty("data").GetBytesFromBase64()];
        Assert.Equal(a.Source, Encoding.UTF8.GetString(bytes));
        var stale = await Assert.ThrowsAsync<McpFailure>(() => app.InvokeAsync("read_asset",
            new { assetId = a.Id, format = "base64", offset, version = "outdated" }));
        Assert.Equal("asset_version_conflict", stale.Code);
        var outside = await Assert.ThrowsAsync<McpFailure>(() => app.InvokeAsync("read_asset", new { path = "Assets/../Studio.nvproj" }));
        Assert.Equal("invalid_reference", outside.Code);
        await app.InvokeAsync("select_assets", new { assetIds = new[] { b.Id, c.Id } });
        await app.InvokeAsync("ping_asset", new { path = a.Path });
        Assert.True(tree.Model.Find(a.Id)!.IsPinged);
        var selection = await app.InvokeAsync("get_asset_selection", new { });
        Assert.Equal([b.Id, c.Id], selection.GetProperty("assetIds").EnumerateArray().Select(value => value.GetGuid()));
        Assert.Equal(revision, app.Studio.Revision);
        Assert.False(app.Studio.Modified);
    }

    [AvaloniaFact]
    public async Task PingingAnotherFolderClearsTheFilterAndPreservesSplitViewMultiSelection()
    {
        var project = AssetFolders.Create(ProjectDocument.CreateDefault("Split"), AssetFolders.Root, "Code");
        var left = new ProjectResource(Guid.NewGuid(), "Assets/Code/Left.hlsli", "float x;");
        var right = new ProjectResource(Guid.NewGuid(), "Assets/Code/Right.hlsli", "float y;");
        await using var app = new McpStudioFixture(project with { Resources = [left, right] });
        var tree = Tree(app);
        tree.Model.TwoColumns = true;
        Assert.True(app.Studio.SelectAssets([left.Id, right.Id]));
        tree.Model.Search = "t:include";
        var before = app.Studio.SelectedAssetIds;
        Assert.Equal(2, before.Length);
        var inspected = false;
        tree.InspectionRequested += _ => inspected = true;
        Assert.True(app.Studio.TryPingAsset(app.Studio.Document.TimelineId));
        Assert.False(tree.Model.Searching);
        Assert.Equal(before, app.Studio.SelectedAssetIds);
        Assert.False(inspected);
    }

    [AvaloniaFact]
    public async Task ImportedMediaSupportsMetadataAndNavigationAfterTheOriginalIsDeleted()
    {
        var project = AssetFolders.Create(ProjectDocument.CreateDefault("Media"), AssetFolders.Root, "Stills");
        await using var app = new McpStudioFixture(project);
        var path = McpFileTests.Image(app, "Outside", SKColors.Red);
        var folders = await app.InvokeAsync("list_asset_folders", new { folder = "Assets" });
        var folderId = Assert.Single(folders.GetProperty("folders").EnumerateArray()).GetProperty("assetId").GetGuid();
        var result = await app.JobAsync("import_media", new { path, folderId });
        File.Delete(path);
        var assetId = result.GetProperty("assets")[0].GetProperty("assetId").GetGuid();
        var unused = await app.InvokeAsync("list_unused_assets", new { query = "t:image", folderId });
        var asset = Assert.Single(unused.GetProperty("assets").EnumerateArray());
        Assert.Equal(assetId, asset.GetProperty("assetId").GetGuid());
        Assert.StartsWith("Assets/Stills/", asset.GetProperty("path").GetString());
        var probe = await app.InvokeAsync("get_media_info", new { assetId });
        Assert.Equal(96, probe.GetProperty("media").GetProperty("width").GetInt32());
        var data = await app.InvokeAsync("read_asset", new { assetId, format = "base64" });
        Assert.NotEmpty(data.GetProperty("data").GetBytesFromBase64());
        await app.InvokeAsync("open_asset", new { assetId = folderId });
        Assert.Equal(folderId, Tree(app).Model.CurrentDirectory!.Id);
        var prior = app.Studio.Revision;
        var stale = await Assert.ThrowsAsync<McpFailure>(() => app.InvokeAsync("ping_asset",
            new { assetId, expectedRevision = prior - 1 }));
        Assert.Equal("revision_conflict", stale.Code);
        Assert.False(Tree(app).Model.Find(assetId)!.IsPinged);
    }

    [AvaloniaFact]
    public async Task PreviewPingsOncePerAssetWhileSeekingNewFrames()
    {
        const string SOURCE = """
            using System.Linq;
            using NanoVideo.Core.Frames;
            using NanoVideo.Scripting;
            [NodeMenu("Tests/Ping")]
            public sealed class Locate
            {
                [Output("layer", "Layer")]
                public DrawCommand[] Layer { get; set; } = [];
                public void Evaluate(FrameContext frame)
                {
                    frame.PingObject(frame.AssetDatabase.FindAssets("t:script").Single());
                    if (frame.FrameIndex > 0)
                    {
                        frame.PingObject(frame.AssetDatabase.FindAssets("t:graph").Single());
                    }
                }
            }
            """;
        var token = TestContext.Current.CancellationToken;
        var scripts = ProjectScripts.Compile([new(Guid.NewGuid(), "Draw", "Locate", SOURCE, [])
        {
            Path = "Assets/Locate.cs"
        }], token).Scripts;
        var node = scripts.Single().AsNode();
        var sink = NodeCatalog.Create("Output", 160, 0);
        var document = GeneratorFixture.Attach(new("Preview", 64, 64, new(30)) { Scripts = scripts },
            new([node, sink], [new(node.Id, "layer", sink.Id, "layer")]));
        await using var app = new McpStudioFixture(document, trustFixture: true);
        var timeline = Assert.IsType<TimelinePanel>(app.Studio.Window.Workbench.Tools.Single(tool =>
            tool.Panel == WorkbenchPanel.Timeline).Body.Content);
        var transport = Assert.IsType<PlaybackViewModel>(timeline.DataContext);
        var tree = Tree(app);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        while (!tree.Model.Find(scripts[0].Id)!.IsPinged)
        {
            await Task.Delay(20, timeout.Token);
        }
        var script = tree.Model.Find(scripts[0].Id)!;
        var repeats = 0;
        script.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(script.IsPinged) && script.IsPinged)
            {
                repeats++;
            }
        };
        transport.Seek(.5);
        while (!tree.Model.Find(document.Graphs[0].Id)!.IsPinged)
        {
            await Task.Delay(20, timeout.Token);
        }
        Assert.Equal(0, repeats);
        Assert.False(app.Studio.Modified);
    }

    [AvaloniaFact]
    public async Task UnsavedGraphsAndAudioClipsUseTheSameDependenciesInTreeAndMcp()
    {
        var audio = new ProjectAsset(Guid.NewGuid(), AssetKind.Audio, "Assets/offline.wav");
        await using var app = new McpStudioFixture(ProjectDocument.CreateDefault("References") with
        {
            Assets = [audio],
            Sequence = new()
            {
                Tracks = [new(Guid.NewGuid(), "FX", TrackKind.Standard)
                {
                    Clips = [new(Guid.NewGuid(), "Sound", ClipKind.Audio, 0, 2) { AssetId = audio.Id }]
                }]
            }
        });
        var tree = Tree(app);
        var timeline = app.Studio.Document.TimelineId;
        Assert.Contains(tree.Model.Find(audio.Id)!.ReferencedBy, row => row.Id == timeline);
        var deps = await app.InvokeAsync("list_dependencies", new { assetId = timeline });
        Assert.Contains(deps.GetProperty("dependencies").EnumerateArray(), item => item.GetProperty("assetId").GetGuid() == audio.Id);
        var refs = await app.InvokeAsync("list_references", new { assetId = audio.Id });
        var usage = Assert.Single(refs.GetProperty("references").EnumerateArray());
        Assert.Equal("asset", usage.GetProperty("property").GetString());
        Assert.Equal(app.Studio.Document.Sequence.Tracks[0].Clips[0].Id, usage.GetProperty("clipId").GetGuid());
        var project = await app.InvokeAsync("get_project", new { });
        var list = await app.InvokeAsync("list_timelines", new { });
        var active = await app.InvokeAsync("get_timeline", new { timelineId = timeline });
        Assert.False(project.TryGetProperty("masterId", out _));
        Assert.False(Assert.Single(list.GetProperty("timelines").EnumerateArray()).TryGetProperty("masterId", out _));
        Assert.False(active.TryGetProperty("masterId", out _));
        app.Studio.CreateSubgraph("Draft");
        var graph = Assert.Single(app.Studio.Document.Graphs);
        var info = await app.InvokeAsync("get_asset", new { path = graph.Path });
        Assert.False(info.GetProperty("asset").GetProperty("missing").GetBoolean());
        var content = await app.InvokeAsync("read_asset", new { assetId = graph.Id });
        Assert.Contains("Draft", content.GetProperty("text").GetString());
        tree.Model.Search = $"ref:{audio.Id} t:timeline";
        Assert.Contains(tree.Model.Visible, row => row.Id == timeline);
        Assert.DoesNotContain(tree.Model.Visible, row => row.Id == graph.Id);
    }

    [AvaloniaFact]
    public void MarkerInputsAreLocalAndDoNotProduceMissingProjectAssetWarnings()
    {
        var marker = new TimelineMarker(Guid.NewGuid(), "Cue", 0, MarkerKind.Point);
        var node = new VisualNode(Guid.NewGuid(), "VfxMarker", "Cue", 0, 0) { AssetId = marker.Id };
        var graph = new GraphAsset(Guid.NewGuid(), "VFX", new([node], [])) { Kind = GraphKind.Vfx };
        var tree = new AssetTreeViewModel();
        tree.SetContext(ProjectDocument.CreateDefault("Markers") with
        {
            Sequence = new() { Markers = [marker] }, Graphs = [graph]
        }, null);
        Assert.False(tree.Find(graph.Id)!.HasWarning);
    }

    [AvaloniaFact]
    public async Task PureEditorToolReadsSelectionAndPingsWithoutReviewOrCommit()
    {
        const string SOURCE = """
            using System.Linq;
            using NanoVideo.Core.Scripting;
            using NanoVideo.Scripting;

            [EditorTool("Assets/Locate")]
            public sealed class Locate
            {
                public EditorChangeSet Plan(EditorSnapshot snapshot, EditorSelection selection)
                {
                    var entry = snapshot.AssetDatabase.FindAssets("t:script").Single();
                    if (selection.ActiveAssetId == entry && selection.AssetIds.Single() == entry &&
                        snapshot.AssetDatabase.ReadAllText(entry).Contains("Assets/Locate"))
                    {
                        snapshot.Editor.PingObject(snapshot.TimelineId);
                    }
                    return EditorChangeSet.Empty(snapshot);
                }
            }
            """;
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Locate", SOURCE, []) { Path = "Assets/Locate.cs" };
        await using var app = new McpStudioFixture(ProjectDocument.CreateDefault("Tools") with { Scripts = [script] }, trustFixture: true);
        var studio = app.Studio;
        var revision = studio.Revision;
        Assert.True(studio.SelectAssets([script.Id]));
        await studio.RunEditorToolAsync(script.Id).WaitAsync(TimeSpan.FromSeconds(25), TestContext.Current.CancellationToken);
        Assert.True(Tree(app).Model.Find(studio.Document.TimelineId)!.IsPinged);
        Assert.Equal(script.Id, studio.ActiveAssetId);
        Assert.Equal(revision, studio.Revision);
        Assert.False(studio.Modified);
        Assert.Empty(studio.Window.OwnedWindows);
    }

    [AvaloniaFact]
    public async Task InspectorButtonReadsAssetsAndPingsWithoutChangingTheClip()
    {
        const string SOURCE = """
            using System.Linq;
            using NanoVideo.Core.Projects;
            using NanoVideo.Scripting;

            [PropertyDrawer(typeof(ClipTransform), nameof(ClipTransform.Opacity))]
            public sealed class Locate : IInspectorEditor
            {
                public void Build(InspectorContext ui)
                {
                    ui.Default("Opacity");
                    if (ui.Button("locate", "Locate"))
                    {
                        ui.Editor.PingObject(ui.AssetDatabase.FindAssets("t:script").Single());
                    }
                }
            }
            """;
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Locate", SOURCE, []) { Path = "Assets/Locate.cs" };
        var clip = new Clip(Guid.NewGuid(), "Shape", ClipKind.Shape, 0, 1) { Shape = new() };
        var track = new Track(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] };
        await using var app = new McpStudioFixture(ProjectDocument.CreateDefault("Inspector") with
        {
            Sequence = new() { Tracks = [track] }, Scripts = [script]
        }, trustFixture: true);
        var window = app.Studio.Window;
        var timeline = Assert.IsType<TimelinePanel>(window.Workbench.Tools.Single(tool =>
            tool.Panel == WorkbenchPanel.Timeline).Body.Content);
        var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
        editor.Select(new(track.Id, clip.Id));
        var revision = app.Studio.Revision;
        window.ShowPanel(WorkbenchPanel.Properties);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        Button? Trigger() => window.GetVisualDescendants().OfType<Button>().FirstOrDefault(button =>
            button.IsEffectivelyVisible && AutomationProperties.GetAutomationId(button) == "InspectorAction-locate");
        while (Trigger() is null)
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            await Task.Delay(20, timeout.Token);
        }
        Trigger()!.Command!.Execute(null);
        while (!Tree(app).Model.Find(script.Id)!.IsPinged)
        {
            await Task.Delay(20, timeout.Token);
        }
        Assert.Equal(revision, app.Studio.Revision);
        Assert.Equal(clip.Id, editor.Selection.ClipId);
    }
}
