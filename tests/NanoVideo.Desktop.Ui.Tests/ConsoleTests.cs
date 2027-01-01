using Avalonia.Controls;
using ToggleButton = Avalonia.Controls.Primitives.ToggleButton;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Diagnostics;
using NanoVideo.Desktop.NodeEditor;
using NanoVideo.Desktop.Playback;
using NanoVideo.Desktop.ScriptProjects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Pipeline;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class ConsoleTests
{
    [Fact]
    public void LatestTracksNewFindingsAndLogsAcrossRescansAndFilters()
    {
        var model = new ConsoleViewModel();
        var timeline = Guid.NewGuid();
        var warning = new ConsoleEntry("Warning", "Asset", "missing");
        var error = new ConsoleEntry("Error", "Script", "CS0103");
        var log = new ConsoleEntry("Log", "Preview", "ready");
        model.SetIssues(timeline, [warning]);
        Assert.Equal(warning, model.Latest);
        model.Append([log]);
        model.SetIssues(timeline, [warning with { }]);
        model.Messages = false;
        model.Query = "no matches";
        Assert.Empty(model.Rows);
        Assert.Equal(log, model.Latest);
        model.SetIssues(timeline, [error, warning]);
        Assert.Equal(error, model.Latest);
        model.SetIssues(timeline, [warning]);
        Assert.Equal(log, model.Latest);
        model.Clear.Execute(null);
        Assert.Equal(warning, model.Latest);
        model.SetIssues(timeline, []);
        Assert.Null(model.Latest);
        model.Append([log]);
        model.Reset();
        Assert.Null(model.Latest);
    }

    [AvaloniaFact]
    public async Task FailedIdeSyncLogsOnceUntilTheProjectRecoversAndHasNoTimelineTarget()
    {
        await using var fixture = new McpStudioFixture();
        var studio = fixture.Studio;
        await fixture.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        var file = studio.File!;
        var path = ScriptWorkspace.ProjectPath(file);
        var original = File.ReadAllBytes(path);
        var console = studio.ConsoleModel;
        console.ShowHistory = true;
        console.Collapse = false;
        var message = UiLanguage.Format("ScriptExternalChange", path);
        File.AppendAllText(path, "<!-- local edit -->");
        studio.Edit(studio.Document with { ScriptNamespace = "Test.One" });
        studio.Edit(studio.Document with { ScriptNamespace = "Test.Two" });
        var entry = Assert.Single(console.Rows, row => row.Message == message);
        Assert.True(entry.Error);
        Assert.Equal("Script", entry.Origin);
        Assert.Equal(studio.Document.Name, entry.ProjectName);
        Assert.EndsWith("<!-- local edit -->", File.ReadAllText(path));
        await studio.LocateConsoleAsync(entry);
        Assert.False(console.CanReturn);
        File.WriteAllBytes(path, original);
        studio.Edit(studio.Document with { ScriptNamespace = "Test.Three" });
        File.AppendAllText(path, "<!-- another edit -->");
        studio.Edit(studio.Document with { ScriptNamespace = "Test.Four" });
        Assert.Equal(2, console.Rows.Count(row => row.Message == message));
    }

    [AvaloniaFact]
    public void StatusShowsTheLatestEntryAndOpensItsConsoleTabAtMinimumWidth()
    {
        var root = Directory.CreateTempSubdirectory("nv-console-status-");
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, new(root.FullName));
        var model = studio.ConsoleModel;
        try
        {
            window.Width = window.MinWidth;
            window.Height = 620;
            window.Show();
            using var initial = window.CaptureRenderedFrame();
            var status = window.ConsoleStatus;
            Assert.False(status.IsVisible);
            var issue = new ConsoleEntry("Warning", "Asset", "Missing font");
            model.SetIssues(Guid.NewGuid(), [issue]);
            window.UpdateLayout();
            var icon = Assert.Single(status.GetVisualDescendants().OfType<WorkbenchIcon>());
            var text = Assert.Single(status.GetVisualDescendants().OfType<TextBlock>());
            Assert.Equal(issue.Icon, icon.Kind);
            Assert.Equal(issue.Message, text.Text);
            var log = studio.OutputLog(Guid.NewGuid(), null);
            log(new("Log", "starting", null, 0, 0, "", null));
            studio.FlushConsole();
            Assert.Equal("starting", text.Text);
            Assert.Equal("Information", icon.Kind);
            log(new("Log", "preparing", null, 0, 0, "", null));
            var failure = new ConsoleEntry("Error", "Export", new string('x', 300) + "\nnext line");
            studio.FlushConsole(failure);
            studio.FlushConsole();
            window.UpdateLayout();
            Assert.True(status.IsVisible);
            Assert.Equal(failure.Icon, icon.Kind);
            Assert.Equal(failure.Message, text.Text);
            Assert.Equal(failure.Message, ToolTip.GetTip(status));
            Assert.True(status.Bounds.Width > 0 && status.Bounds.Right < window.TaskCenter.Bounds.Left);
            Assert.True(window.TaskCenter.Bounds.Right < window.CanvasSize.Bounds.Left);
            Assert.True(window.FrameRate.Bounds.Right <= window.ClientSize.Width);
            status.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            using var opened = window.CaptureRenderedFrame();
            Assert.True(model.ShowHistory);
            Assert.Equal(["starting", "preparing", failure.Message], model.Rows.Select(row => row.Message));
            Assert.Equal(failure, model.Selected);
            var view = Assert.Single(window.GetVisualDescendants().OfType<ConsoleView>());
            Assert.True(view.MessagesList.Bounds.Height >= 25);
            Assert.True(view.MessagesList.Bounds.Bottom <= view.Details.Bounds.Top);
            Assert.True(view.Details.Bounds.Bottom <= view.Bounds.Height);
            model.Append([failure]);
            status.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(2, model.Selected?.Count);
            model.Clear.Execute(null);
            status.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(model.ShowIssues);
            Assert.Equal(issue, model.Selected);
            model.Reset();
            Assert.False(status.IsVisible);
            Assert.True(window.ProjectName.IsVisible);
        }
        finally
        {
            window.Close();
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public void LevelFiltersAndRowsUseTheSameThreeDistinctIcons()
    {
        var view = new ConsoleView();
        var window = new Window { Width = 860, Height = 240, Content = view };
        var entries = new ConsoleEntry[]
        {
            new("Error", "Script", "CS0103"),
            new("Warning", "Shader", "unused"),
            new("Info", "Composition", "pending")
        };
        view.Model.SetIssues(Guid.NewGuid(), entries);
        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            var shapes = new HashSet<string>();
            foreach (var (entry, key) in entries.Zip(new[] { "Console.Errors", "Console.Warnings", "Console.Messages" }))
            {
                var filter = view.GetVisualDescendants().OfType<ToggleButton>()
                    .Single(button => Equals(button.Content, UiLanguage.Get(key)));
                var icon = Assert.Single(filter.GetVisualDescendants().OfType<WorkbenchIcon>());
                var row = view.GetVisualDescendants().OfType<ListBoxItem>().Single(item => Equals(item.DataContext, entry));
                var rowIcon = Assert.Single(row.GetVisualDescendants().OfType<WorkbenchIcon>());
                Assert.Equal(entry.Icon, icon.Kind);
                Assert.Equal(icon.Kind, rowIcon.Kind);
                Assert.Equal(icon.Foreground, rowIcon.Foreground);
                Assert.True(shapes.Add(WorkbenchIcon.PathData(icon.Kind)));
                filter.IsChecked = false;
                Assert.DoesNotContain(entry, view.Model.Rows);
                Assert.True(icon.Opacity < 1);
                filter.IsChecked = true;
                Assert.Equal(1, icon.Opacity);
                window.UpdateLayout();
            }
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void ThirtySixThousandLogsKeepTheNewestHistoryAndDistinctInstances()
    {
        var model = new ConsoleViewModel();
        var active = Guid.NewGuid();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var problem = new ConsoleEntry("Error", "Script", "CS0103", "Assets/broken.cs");
        model.SetIssues(active, [problem]);
        for (var batch = 0; batch < 360; batch++)
        {
            model.Append(Enumerable.Range(batch * 100, 100).Select(index =>
                new ConsoleEntry("Log", "Preview", "frame", "Assets/flow.cs", TimelineId: active,
                    EffectId: index % 2 == 0 ? first : second, Line: 12, Frame: index)));
        }
        Assert.Equal(problem, Assert.Single(model.Rows));
        Assert.Equal(35999, model.Latest?.Frame);
        model.ShowHistory = true;
        Assert.Equal(2, model.Rows.Count);
        Assert.Equal(ConsoleViewModel.HISTORY_CAPACITY, model.Rows.Sum(row => row.Count));
        Assert.Equal(35999, model.Rows.Single(row => row.EffectId == second).Frame);
        model.Collapse = false;
        Assert.Equal(ConsoleViewModel.HISTORY_CAPACITY, model.Rows.Count);
        Assert.Equal(36000 - ConsoleViewModel.HISTORY_CAPACITY, model.Rows.First().Frame);
        Assert.Equal(35999, model.Rows.Last().Frame);
        model.Clear.Execute(null);
        Assert.Empty(model.Rows);
        model.ShowIssues = true;
        Assert.Equal(problem, Assert.Single(model.Rows));
    }

    [Fact]
    public void MissingLinkedAndRunFontsIdentifyTheirClipAndInvalidFace()
    {
        var root = Directory.CreateTempSubdirectory("nv-font-report-");
        try
        {
            var preset = Guid.NewGuid();
            var font = Guid.NewGuid();
            var style = new TextStyleAsset(preset, new() { FontAssetId = font, FaceIndex = 7 });
            var text = new TextLayer("ab")
            {
                StyleId = preset, Runs = [new(1, 2, new() { Family = "Missing-0123456" },
                    [nameof(TextStyle.FontAssetId), nameof(TextStyle.Family)])]
            };
            var clip = new Clip(Guid.NewGuid(), "title", ClipKind.Text, 0, 1) { Text = text };
            var document = ProjectDocument.CreateDefault("show") with
            {
                Sequence = new() { Tracks = [new(Guid.NewGuid(), "caption", TrackKind.Standard) { Clips = [clip] }] },
                Resources =
                [
                    new(preset, "Assets/style.nvstyle", System.Text.Json.JsonSerializer.Serialize(style)),
                    new(font, "Assets/missing.ttc")
                ]
            };
            var file = TimelineFiles.Prepare(new(Path.Combine(root.FullName, "demo.nvproj"), document));
            var issues = new ProjectDiagnostics(file).Inspect([], TestContext.Current.CancellationToken);
            Assert.Contains(issues, i => i.ClipId == clip.Id && i.Warning && i.Message.Contains("missing.ttc") &&
                i.AssetId == preset && i.Message.Contains('7'));
            Assert.Contains(issues, i => i.ClipId == clip.Id && i.Warning && i.Message.Contains("Missing-0123456"));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task RepeatedFailedBuildsReplaceCurrentProblemsAndRecoveryKeepsOnlyRuntimeHistory()
    {
        var root = Directory.CreateTempSubdirectory("nv-console-build-");
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false, OpenScriptsExternally = false });
        StudioController studio = new(window, host);
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Shared", """
            public static class Shared
            {
                public static int Value => 42;
            }
            """, []) { Path = "Assets/Shared.cs" };
        var project = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("diagnostics") with
        {
            Scripts = [script]
        });
        var trust = new ScriptTrust();
        trust.Open(root.FullName, project.Path);
        trust.Grant(true);
        try
        {
            studio.Attach(project);
            window.Show();
            var model = studio.ConsoleModel;
            var path = Path.Combine(project.DirectoryPath, script.Path);
            var previous = Assert.IsType<ScriptVersion>(LastScriptBuild.Load(root.FullName, project));
            Assert.True(previous.Build.FromCache);
            File.WriteAllText(path, script.Source.Replace("42", "Missing0"));
            studio.Attach(ProjectStore.Open(project.Path));
            Assert.True(studio.KeepRunningVersion);
            Assert.True(studio.TryPlaybackFile(studio.File!, out var fallback, out _));
            Assert.Equal(script.Source, Assert.Single(fallback.Document.Scripts).Source);
            var cached = ProjectScripts.CompileProject(fallback.Document.Scripts, fallback.Document.Resources, null,
                true, TestContext.Current.CancellationToken, fallback.CacheProjectDirectory);
            Assert.Equal(previous.Build.CacheKey, cached.CacheKey);
            Assert.True(cached.FromCache);
            model.Append([new("Warning", "Preview", "old frame", AssetId: script.Id, Line: 3),
                new("Error", "Export", "render failure", AssetId: script.Id, Line: 3)]);
            for (var i = 1; i <= 3; i++)
            {
                var stale = studio.RefreshDiagnosticsAsync();
                var symbol = $"Missing{i}";
                File.WriteAllText(path, script.Source.Replace("42", symbol));
                studio.Edit(ProjectStore.Open(project.Path).Document);
                await Task.WhenAll(stale, studio.RefreshDiagnosticsAsync());
                var issue = Assert.Single(model.Rows, r => r.AssetId == script.Id && r.Origin == "Script");
                Assert.True(issue.Error);
                Assert.Contains("CS0103", issue.Message);
                Assert.Contains(symbol, issue.Message);
                Assert.Equal(script.Path, issue.Path);
                Assert.Equal(3, issue.Line);
                Assert.Equal(script.Source.Split('\n')[2].IndexOf("42", StringComparison.Ordinal) + 1, issue.Column);
                Assert.True(studio.KeepRunningVersion);
            }
            File.WriteAllText(path, script.Source);
            studio.Edit(ProjectStore.Open(project.Path).Document);
            await studio.RefreshDiagnosticsAsync();
            Assert.False(studio.KeepRunningVersion);
            Assert.DoesNotContain(model.Rows, r => r.AssetId == script.Id);
            model.ShowHistory = true;
            Assert.Equal(["Preview", "Export"], model.Rows.Where(r => r.AssetId == script.Id).Select(r => r.Origin));
            Assert.DoesNotContain(model.Rows, r => r.Message.Contains("CS0103", StringComparison.Ordinal));
            var inspection = studio.RefreshDiagnosticsAsync();
            studio.Attach(ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("another")));
            await Task.WhenAll(inspection, studio.RefreshDiagnosticsAsync());
            Assert.True(model.ShowIssues);
            Assert.DoesNotContain(model.Rows, r => r.AssetId == script.Id);
            model.ShowHistory = true;
            Assert.Empty(model.Rows);
        }
        finally
        {
            studio.Attach(project);
            window.Close();
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public void FilterAndClearHistoryKeepCurrentProblemsAndSelectionIndependent()
    {
        var view = new ConsoleView();
        var model = view.Model;
        var window = new Window { Width = 860, Height = 240, Content = view };
        var id = Guid.NewGuid();
        var warning = new ConsoleEntry("Warning", "Preview", "speed", "Assets/helper.cs", TimelineId: id,
            Stack: "Star.Flash", Line: 7, Frame: 1);
        var error = new ConsoleEntry("Error", "Shader", "variable", "Assets/test.hlsl", Line: 4);
        model.SetIssues(id, [error]);
        model.Append([warning, warning with { Frame = 2 }, warning with { TimelineId = Guid.NewGuid() }]);
        try
        {
            window.Show();
            using var capture = window.CaptureRenderedFrame();
            Assert.NotNull(capture);
            Assert.Equal(error, Assert.Single(model.Rows));
            var history = view.GetVisualDescendants().OfType<ToggleButton>().Single(b => b.Name == "History");
            history.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(model.ShowHistory);
            Assert.Equal(2, model.Rows.Count);
            model.ActiveOnly = true;
            var first = Assert.Single(model.Rows);
            Assert.Equal(2, first.Count);
            Assert.Equal(2, first.Frame);
            model.Selected = first;
            Assert.Contains("Assets/helper.cs (7,0)", model.Selected.Details);
            model.Query = "flash";
            Assert.Single(model.Rows);
            model.Collapse = false;
            Assert.Equal(2, model.Rows.Count);
            model.Warnings = false;
            Assert.Empty(model.Rows);
            model.Warnings = true;
            model.Query = "";
            model.Clear.Execute(null);
            Assert.Empty(model.Rows);
            model.ShowIssues = true;
            Assert.Equal(error, Assert.Single(model.Rows));
            Assert.False(model.HasDetails);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task DormantTimelineAndSubgraphCanBeLocatedByStableIdentifiers()
    {
        var root = Directory.CreateTempSubdirectory("nv-console-");
        var window = App.CreateMainWindow();
        StudioController studio = new(window, new(root.FullName));
        var broken = new Clip(Guid.NewGuid(), "same", ClipKind.Image, 0, 2) { AssetId = Guid.NewGuid() };
        var track = new Track(Guid.NewGuid(), "track", TrackKind.Standard) { Clips = [broken] };
        var child = Subgraphs.Create("child");
        var reference = Subgraphs.Instance(child, 0, 0);
        var parent = new GraphAsset(Guid.NewGuid(), "parent", new([reference], []));
        var project = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("diagnostics") with
        {
            Sequence = new() { Tracks = [track] }, Graphs = [parent, child]
        });
        var dormant = project.Document.TimelineId;
        project = ProjectStore.Persist(project with { Document = TimelineFiles.Create(project.Document, "active") });
        try
        {
            studio.Attach(project);
            window.Show();
            window.ShowPanel(WorkbenchPanel.Console);
            await studio.RefreshDiagnosticsAsync();
            var item = Assert.Single(studio.ConsoleModel.Rows, r => r.ClipId == broken.Id);
            Assert.Equal(dormant, item.TimelineId);
            Assert.NotEqual(dormant, studio.Document.TimelineId);
            await studio.LocateConsoleAsync(item);
            Assert.Equal(dormant, studio.Document.TimelineId);
            var panel = window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Timeline).Body.Content;
            var view = Assert.IsType<TimelinePanel>(panel);
            Assert.Equal(broken.Id, Assert.IsType<PlaybackViewModel>(view.DataContext).Editor.Selection.ClipId);
            var node = child.Graph.Nodes.First();
            var expanded = GraphReferences.InstanceId(reference.Id, node.Id);
            await studio.LocateConsoleAsync(new("Error", "Graph", "issue", GraphId: parent.Id, NodeId: expanded));
            var editor = Assert.IsType<GraphEditorView>(window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Graph).Body.Content);
            Assert.Contains(node.Id, editor.SelectedIds);
            Assert.Contains(node.Id, studio.CurrentGraph.Nodes.Select(n => n.Id));
        }
        finally
        {
            studio.Attach(project);
            window.Close();
            root.Delete(true);
        }
    }

    [Fact]
    public async Task ScriptLogFromAPreviewFrameIdentifiesItsEffectAndTimeline()
    {
        const string SOURCE = """
            using NanoVideo.Core.Frames;
            using NanoVideo.Scripting;
            [NodeMenu("Effects/Log")]
            public sealed class Logger
            {
                [Output("layer", "Layer")]
                public DrawCommand[] Layer { get; set; } = [];
                public void Evaluate(FrameContext frame) => Debug.Log("running");
            }
            """;
        var build = ProjectScripts.Compile([new(Guid.NewGuid(), "Draw", "logger", SOURCE, [])
        {
            Path = "Assets/Items/Logger.cs"
        }], TestContext.Current.CancellationToken);
        var script = Assert.Single(build.Scripts);
        var draw = script.AsNode();
        var sink = NodeCatalog.Create("Output", 150, 0);
        var doc = GeneratorFixture.Attach(new("logs", 32, 32, new(60)) { Scripts = build.Scripts },
            new([draw, sink], [new(draw.Id, "layer", sink.Id, "layer")]));
        var file = TimelineFiles.Prepare(new(Path.GetFullPath("logs.nvproj"), doc));
        var token = TestContext.Current.CancellationToken;
        using var pipeline = await FramePipeline.LoadAsync(file, token, trusted: true);
        var logs = new List<ScriptLog>();
        pipeline.ScriptLogged += logs.Add;
        _ = await pipeline.EvaluateAsync(new(2, new(60)), token);
        var item = Assert.Single(logs);
        Assert.Equal(script.Path, item.Path);
        Assert.Equal(file.Document.TimelineId, item.TimelineId);
        Assert.Equal(doc.Sequence.Tracks.Single().Clips.Single().Generator!.Id, item.EffectId);
        Assert.Equal(doc.Graphs.Single().Id, item.GraphId);
        Assert.Equal(draw.Id, item.NodeId);
        Assert.Equal(2, item.FrameIndex);
    }
}
