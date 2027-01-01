using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class InspectorSceneTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("inspector-scene-");

    private ProjectFile Project(GraphAsset graph) => new(Path.Combine(folder.FullName, "scene.nvproj"),
        new("Scene", 160, 90, new(24)) { Graphs = [graph] });

    private static async Task<SKColor[]> Frame(FramePipeline pipeline, int frame)
    {
        var draw = await pipeline.EvaluatePreviewAsync(new(frame, new(24)), TestContext.Current.CancellationToken, new());
        using var bitmap = new SKBitmap(160, 90, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear();
        draw(canvas);
        return bitmap.Pixels;
    }

    [AvaloniaTheory]
    [InlineData(GraphKind.Generator)]
    [InlineData(GraphKind.Shader)]
    [InlineData(GraphKind.Filter)]
    [InlineData(GraphKind.Subgraph)]
    [InlineData(GraphKind.Vfx)]
    [InlineData(GraphKind.Transition)]
    public async Task GraphPreviewUsesRealComponentsAndRewindsWithoutTouchingTheProject(GraphKind kind)
    {
        var graph = EffectGraphs.Create(kind, "Test");
        var file = Project(graph);
        var scene = new InspectorScene(file, graph.Id, graph);
        var snapshot = scene.Snapshot();
        Assert.Empty(file.Document.Sequence.Tracks);
        Assert.Same(graph, Assert.Single(file.Document.Graphs));
        var token = TestContext.Current.CancellationToken;
        using var pipeline = await FramePipeline.LoadAsync(snapshot, token);
        var first = await Frame(pipeline, 24);
        var last = await Frame(pipeline, 90);
        Assert.Contains(first, color => color.Red + color.Blue + color.Green > 0);
        if (kind is GraphKind.Transition or GraphKind.Vfx)
        {
            Assert.False(first.SequenceEqual(last));
        }
        if (kind == GraphKind.Transition)
        {
            var mid = await Frame(pipeline, 60);
            Assert.False(mid.SequenceEqual(first));
            Assert.False(mid.SequenceEqual(last));
        }
        Assert.Equal(first, await Frame(pipeline, 24));
        using var reference = await FramePipeline.LoadAsync(snapshot, token);
        Assert.Equal(last, await Frame(reference, 90));
    }

    [AvaloniaTheory]
    [InlineData(GraphKind.Property)]
    [InlineData(GraphKind.Script)]
    [InlineData(GraphKind.ShaderSubgraph)]
    public void LogicPreviewsUsePortTypesAndPrivateInputValues(GraphKind kind)
    {
        var graph = EffectGraphs.Create(kind, "Values");
        var file = Project(graph);
        var model = new InspectorScene(file, graph.Id, graph);
        Assert.True(model.IsLogic);
        var value = model.CompileValues();
        var input = Assert.Single(model.Parameters);
        model.SetValue(input.Key, 0, 12);
        var modified = model.CompileValues();
        Assert.NotEqual(value(0, default), modified(0, default));
        Assert.Contains("12", modified(0, default));
        if (kind == GraphKind.Script)
        {
            Assert.NotEqual(modified(0, default), modified(1, default));
        }
        Assert.Equal(value(0, default), new InspectorScene(file, graph.Id, graph).CompileValues()(0, default));
    }

    [AvaloniaFact]
    public void MissingAudioCanBeSuppliedLocallyAndTimelineContextHidesStandaloneSettings()
    {
        var audio = NodeCatalog.Create("Audio", 0, 0);
        var source = new ProjectAsset(Guid.NewGuid(), AssetKind.Audio, "Assets/sample.wav");
        var template = EffectGraphs.Create(GraphKind.Generator, "Audio test");
        var graph = template with { Graph = template.Graph with { Nodes = [.. template.Graph.Nodes, audio] } };
        var clip = new Clip(Guid.NewGuid(), "Layer", ClipKind.Effect, 0, 3) { Generator = new(Guid.NewGuid(), graph.Id) };
        var project = Project(graph);
        var file = TimelineFiles.Prepare(project with
        {
            Document = project.Document with
            {
                Assets = [source],
                Sequence = new() { Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] }] }
            }
        });
        var scene = new InspectorScene(file, graph.Id, graph);
        Assert.Throws<InvalidDataException>(() => scene.Snapshot());
        var view = new InspectorScenePreview(scene, (snapshot, token) => FramePipeline.LoadAsync(snapshot, token));
        var tool = new WorkbenchTool(WorkbenchPanel.Properties);
        tool.ShowPreview(view, action: view.Settings);
        var window = new Window { Content = tool.DockHost, Width = 340, Height = 640 };
        try
        {
            window.Show();
            window.UpdateLayout();
            var settings = Assert.IsType<Button>(view.Settings);
            var popup = Assert.IsType<Flyout>(settings.Flyout);
            popup.ShowAt(settings);
            Dispatcher.UIThread.RunJobs();
            var scroll = Assert.IsType<ScrollViewer>(popup.Content);
            var fields = Assert.IsType<StackPanel>(scroll.Content);
            var rows = fields.Children.OfType<InspectorRow>().ToArray();
            var context = Assert.IsType<ComboBox>(rows[0].Editor);
            var input = Assert.IsType<ComboBox>(rows[1].Editor);
            input.SelectedIndex = 1;
            var key = audio.Id.ToString("N");
            Assert.Equal(source.Id, scene.Snapshot().Document.Sequence.Tracks[0].Clips[0].Generator!.Bindings[key]);
            context.SelectedIndex = 1;
            Assert.False(rows[1].IsVisible);
            Assert.Equal(file.Document.TimelineId, scene.Snapshot().Document.TimelineId);
            context.SelectedIndex = 0;
            Assert.True(rows[1].IsVisible);
            Assert.Equal(source.Id, scene.Snapshot().Document.Sequence.Tracks[0].Clips[0].Generator!.Bindings[key]);
            input.SelectedIndex = 0;
            Assert.Throws<InvalidDataException>(() => scene.Snapshot());
            Assert.Empty(clip.Generator.Bindings);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ManyInputsStayInTheSettingsFlyoutAndOnlyChangeThisPreview()
    {
        var filter = EffectGraphs.Create(GraphKind.Filter, "Filter");
        var controls = Enumerable.Range(0, 16).Select(i => Subgraphs.Port(true, $"Input {i}", "Number", 0, i, i + 1)).ToArray();
        var graph = filter with { Graph = filter.Graph with { Nodes = [.. filter.Graph.Nodes, .. controls] } };
        var file = Project(graph);
        var scene = new InspectorScene(file, graph.Id, graph);
        var view = new InspectorScenePreview(scene, (snapshot, token) => FramePipeline.LoadAsync(snapshot, token));
        var tool = new WorkbenchTool(WorkbenchPanel.Properties);
        tool.ShowPreview(view, action: view.Settings);
        var window = new Window { Content = tool.DockHost, Width = 340, Height = 640 };
        try
        {
            window.Show();
            window.UpdateLayout();
            var height = view.Bounds.Height;
            var settings = Assert.IsType<Button>(view.Settings);
            var popup = Assert.IsType<Flyout>(settings.Flyout);
            Assert.Null(popup.Content);
            Assert.Empty(view.GetVisualDescendants().OfType<InspectorRow>());
            popup.ShowAt(settings);
            Dispatcher.UIThread.RunJobs();
            var scroll = Assert.IsType<ScrollViewer>(popup.Content);
            var group = Assert.Single(scroll.GetVisualDescendants().OfType<InspectorSection>());
            Assert.False(group.IsExpanded);
            group.IsExpanded = true;
            Dispatcher.UIThread.RunJobs();
            var rows = Assert.IsType<StackPanel>(group.Body).Children.OfType<InspectorRow>().ToArray();
            Assert.True(rows.Length >= controls.Length);
            var editors = Assert.IsType<Avalonia.Controls.Primitives.UniformGrid>(rows[^1].Editor);
            Assert.IsType<ScalarEditor>(Assert.Single(editors.Children)).Value = 42;
            Assert.Equal(42, scene.Parameters[controls[^1].Id].Scalar);
            Assert.Equal(16, new InspectorScene(file, graph.Id, graph).Parameters[controls[^1].Id].Scalar);
            Assert.Equal(height, view.Bounds.Height);
            Assert.IsType<InspectorSection>(tool.Preview.Content).IsExpanded = false;
            Assert.False(popup.IsOpen);
            Assert.False(settings.IsVisible);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task TimelineSelectionDoesNotChangeTheWorkingTimelineAndCollapseReleasesTheRenderer()
    {
        var file = TimelineFiles.Prepare(new(Path.Combine(folder.FullName, "Timeline.nvproj"),
            new ProjectDocument("Working", 160, 90, new(24))));
        var selected = TimelineFiles.Create(file.Document, "Scene");
        var clip = new Clip(Guid.NewGuid(), "Layer", ClipKind.Shape, 0, 3) { Shape = new() { Fill = 0xFFDD4444 } };
        selected = selected with
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] }] }
        };
        var saved = TimelineFiles.Select(selected, file.Document.TimelineId);
        await using var app = new McpStudioFixture(saved);
        var window = app.Studio.Window;
        var assets = Assert.IsType<AssetTreeView>(window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Assets).Body.Content);
        var inspector = window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Properties);
        window.ShowPanel(WorkbenchPanel.Properties);
        assets.SelectResource(selected.TimelineId);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var section = Assert.IsType<InspectorSection>(inspector.Preview.Content);
        section.IsExpanded = true;
        var view = Assert.IsType<InspectorScenePreview>(section.Body);
        Assert.Null(view.Settings);
        var active = Assert.IsType<InspectorScenePlayback>(view.Session);
        for (var i = 0; i < 300 && view.Frame.Source is null; i++)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
        Assert.True(view.Frame.Source is not null, view.Status.Text);
        Assert.Equal(3, active.Duration);
        active.Position = .25;
        active.TogglePlayback();
        Assert.True(active.IsPlaying);
        section.IsExpanded = false;
        await active.Completion.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.False(active.IsPlaying);
        Assert.Null(view.Frame.Source);
        Assert.Null(view.Session);
        Assert.Equal(file.Document.TimelineId, app.Studio.Document.TimelineId);
        Assert.Equal(saved.Sequence.Tracks.Length, app.Studio.Document.Sequence.Tracks.Length);
    }

    public void Dispose() => folder.Delete(true);
}
