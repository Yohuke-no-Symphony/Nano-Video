using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Editors;
using NanoVideo.Desktop.Extensions;
using NanoVideo.Desktop.Startup;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed partial class EditorWindowTests
{
    [AvaloniaFact]
    public async Task PublishedProjectExamplePreservesCommittedCoordinatesAndCanCancelAPreview()
    {
        static string Read(string name)
        {
            using var stream = typeof(EditorWindowTests).Assembly.GetManifestResourceStream("EditorSample." + name)!;
            using var input = new StreamReader(stream);
            return input.ReadToEnd();
        }
        var names = new[] { "Guides", "Fade" };
        var views = new[] { "Guides.axaml", "Guides.Styles.axaml", "Opacity.axaml" };
        var project = Project() with
        {
            Scripts = names.Select(name => new ScriptAsset(Guid.NewGuid(), "Code", name, Read(name + ".cs"), [])
            {
                Path = $"Assets/Editor/{name}.cs"
            }).ToArray(),
            Resources = views.Select(name => new ProjectResource(Guid.NewGuid(), $"Assets/Editor/{name}", Read(name))).ToArray()
        };
        await using var fixture = new McpStudioFixture(project, trustFixture: true);
        var studio = fixture.Studio;
        await studio.OpenScriptWindowAsync("sample.guides");
        var session = Assert.Single(studio.ScriptWindows).Value;
        await Wait(studio.Window, () => session.DrawCount > 0 || session.HasError);
        Assert.Null(session.Error);
        var vector = session.Content!.GetLogicalDescendants().OfType<VectorEditor>().Single();
        session.Post(new("drag", "guides", X: 420, Y: 62));
        await Wait(studio.Window, () => vector.X == 420);
        Assert.Equal("500,80", session.LocalState);
        session.Post(new("cancel", "guides"));
        await Wait(studio.Window, () => vector.X == 500);
        session.Post(new("up", "guides", X: 153, Y: 29));
        await Wait(studio.Window, () => vector.X == 153);
        Assert.Equal("153,29", session.LocalState);
        Assert.False(studio.Modified);
    }

    [AvaloniaFact]
    public async Task ScriptControlsOpenFocusAndCreateResourceWindowsAndRecoverFromRuntimeFailure()
    {
        var project = Project();
        var script = project.Scripts.Single() with
        {
            Source = """
                using NanoVideo.Scripting;
                [EditorWindowMenu("Tools/Controls", Id = "lab")]
                public sealed class Tool : EditorWindow
                {
                    private string title = "Ready";
                    private int selected;
                    public override string SaveState() => title;
                    public override void RestoreState(string state) => title = state;
                    public override void CreateGUI(EditorWindowContext ui)
                    {
                        if (ui.Event.Kind == "open")
                        {
                            ui.Repaint();
                        }
                        ui.ToolBar("tools", () =>
                        {
                            if (ui.Button("focus", "Open"))
                            {
                                ui.GetWindow<Tool>(ui.Snapshot.Clips[0].Id);
                            }
                            if (ui.Button("create", "New"))
                            {
                                ui.CreateWindow<Tool>(ui.Snapshot.Clips[0].Id);
                            }
                            if (ui.Button("close", "Close"))
                            {
                                ui.Close();
                            }
                            if (ui.Button("fail", "Fail"))
                            {
                                throw new System.Exception("Click error");
                            }
                        });
                        ui.Row("line", () =>
                        {
                            title = ui.Text("name", title);
                            ui.Number("amount", .25);
                            ui.Toggle("enabled", "Active", true);
                        });
                        ui.Column("details", () =>
                        {
                            selected = ui.List("choices", ["A", "B"], selected);
                            ui.Tree("tree", ["Scene/Left", "Scene/Right"], selected);
                        });
                        ui.Label("heading", title);
                    }
                }
                """
        };
        await using var fixture = new McpStudioFixture(project with { Scripts = [script] }, trustFixture: true);
        var studio = fixture.Studio;
        var window = studio.Window;
        await studio.OpenScriptWindowAsync("lab");
        var root = Assert.Single(studio.ScriptWindows).Value;
        await Wait(window, () => root.DrawCount >= 2 || root.HasError);
        Assert.Null(root.Error);
        T Find<T>(string name) where T : Control =>
            root.Content!.GetLogicalDescendants().OfType<T>().Single(item => item.Name == name);
        Find<TextBox>("name").Text = "Renamed";
        Find<ListBox>("choices").SelectedIndex = 1;
        await Wait(window, () => Label(root) == "Renamed" &&
            Find<TreeView>("tree").SelectedItem is TreeViewItem { Header: "Right" });
        Assert.Equal(.25m, Find<NumericUpDown>("amount").Value);
        Assert.True(Find<CheckBox>("enabled").IsChecked);
        root.Post(new("click", "fail"));
        await Wait(window, () => root.HasError);
        Assert.False(root.Content!.IsEnabled);
        root.Retry.Execute(null);
        await Wait(window, () => !root.HasError && Label(root) == "Renamed");
        root.Post(new("click", "focus"));
        await Wait(window, () => studio.ScriptWindows.Count == 2);
        var focused = studio.ScriptWindows.Values.Single(item => item != root);
        Assert.Equal(studio.Document.Sequence.Tracks.Single().Clips.Single().Id, focused.AssetId);
        await Wait(window, () => focused.DrawCount >= 2);
        focused.Post(new("click", "focus"));
        await Wait(window, () => focused.DrawCount >= 3);
        Assert.Equal(2, studio.ScriptWindows.Count);
        focused.Post(new("click", "create"));
        await Wait(window, () => studio.ScriptWindows.Count == 3);
        var created = studio.ScriptWindows.Values.Single(item => item != root && item != focused);
        await Wait(window, () => created.DrawCount >= 2);
        created.Post(new("click", "close"));
        await Wait(window, () => created.IsDisposed);
        Assert.Equal(2, studio.ScriptWindows.Count);
    }

    [AvaloniaFact]
    public async Task RestartAndProjectSwitchPreserveOnlyDeclaredStateAndTheCorrectFloatingInstance()
    {
        var project = Project();
        var script = project.Scripts.Single() with
        {
            Source = SOURCE.Replace("private int count;", """
                private int count;
                private int drafts;
                public override string SaveLocalState() => count.ToString();
                public override void RestoreLocalState(string state) => count = int.Parse(state);
                """).Replace("count++;", "count++; drafts++;")
                .Replace("\"Sample \" + count", "\"Sample \" + count + \" draft \" + drafts")
        };
        await using var fixture = new McpStudioFixture(project with { Scripts = [script] }, trustFixture: true);
        var studio = fixture.Studio;
        var file = studio.File!;
        var other = ProjectCreationService.Create(Path.Combine(fixture.Root, "Other"), Project());
        await studio.OpenScriptWindowAsync("Counter");
        var first = Assert.Single(studio.ScriptWindows);
        await Wait(studio.Window, () => first.Value.DrawCount > 0);
        first.Value.Post(new("click", "increment"));
        await Wait(studio.Window, () => Label(first.Value) == "Sample 1 draft 1");
        studio.Window.Workbench.CloseEditor(first.Key);
        await studio.OpenScriptWindowAsync("Counter");
        var saved = Assert.Single(studio.ScriptWindows);
        await Wait(studio.Window, () => Label(saved.Value) == "Sample 1 draft 0");
        studio.Window.Workbench.FloatEditor(saved.Key);
        await studio.OpenScriptWindowAsync("Counter", create: true);
        var another = studio.ScriptWindows.Single(pair => pair.Key != saved.Key);
        await Wait(studio.Window, () => Label(another.Value) == "Sample 0 draft 0");
        saved.Value.Post(new("click", "increment"));
        await Wait(studio.Window, () => Label(saved.Value) == "Sample 2 draft 1");
        saved.Value.Post(new("up", "pad"));
        studio.Attach(other);
        Assert.True(saved.Value.IsDisposed);
        Assert.True(another.Value.IsDisposed);
        Assert.Empty(studio.ScriptWindows);
        Assert.Equal("A", studio.Document.Sequence.Tracks.Single().Clips.Single().Text!.Content);
        studio.Attach(file);
        Assert.Equal(2, studio.ScriptWindows.Count);
        await Wait(studio.Window, () => Label(studio.ScriptWindows[saved.Key]) == "Sample 2 draft 0");
        Assert.True(await studio.RequestCloseAsync(UnsavedPolicy.Discard));
        var reopened = new StudioController(App.CreateMainWindow(), new(fixture.Host.DirectoryPath));
        try
        {
            reopened.Attach(ProjectStore.Open(file.Path));
            reopened.Window.Show();
            await reopened.ProjectEditorLoading;
            Assert.Equal(2, reopened.ScriptWindows.Count);
            await Wait(reopened.Window, () => Label(reopened.ScriptWindows[saved.Key]) == "Sample 2 draft 0" &&
                Label(reopened.ScriptWindows[another.Key]) == "Sample 0 draft 0");
            var layout = reopened.Window.Workbench.Capture();
            Assert.Contains(layout.Floating, window => window.Content.EditorIds.Contains(saved.Key));
            Assert.Contains(another.Key, layout.Main.EditorIds);
            Assert.Equal("A", reopened.Document.Sequence.Tracks.Single().Clips.Single().Text!.Content);
        }
        finally
        {
            await reopened.RequestCloseAsync(UnsavedPolicy.Discard);
        }
    }

    [AvaloniaFact]
    public async Task BadScriptAndFirstDrawLeaveTheLiveInstanceInteractiveUntilAValidReplacement()
    {
        await using var fixture = new McpStudioFixture(Project(), trustFixture: true);
        var studio = fixture.Studio;
        await studio.OpenScriptWindowAsync("Counter");
        var session = Assert.Single(studio.ScriptWindows).Value;
        await Wait(studio.Window, () => Label(session) == "Sample 0");
        var script = studio.Document.Scripts.Single();
        var first = session.Content;
        studio.Edit(studio.Document with { Scripts = [script with { Source = SOURCE + "!" }] });
        await Wait(studio.Window, () => session.HasError);
        Assert.True(first!.IsEnabled);
        session.Post(new("click", "increment"));
        await Wait(studio.Window, () => Label(session) == "Sample 1");
        Assert.True(session.HasError);
        var fail = SOURCE.Replace("count = int.Parse(state)", "throw new System.Exception(\"bad restore\")");
        studio.Edit(studio.Document with { Scripts = [script with { Source = fail }] });
        await Wait(studio.Window, () => session.Error?.Contains("bad restore") == true);
        Assert.Same(first, session.Content);
        session.Post(new("click", "increment"));
        await Wait(studio.Window, () => Label(session) == "Sample 2");
        studio.Edit(studio.Document with { Scripts = [script] });
        await Wait(studio.Window, () => !session.HasError && Label(session) == "Sample 2");
        Assert.NotSame(first, session.Content);
    }

    [AvaloniaFact]
    public async Task RealPointerCaptureEscapeAndWheelReachTheWorkerAndOnlyReleaseCommits()
    {
        var project = Project();
        var script = project.Scripts.Single() with
        {
            Source = SOURCE.Replace("private int count;", "private int count; private string seen = \"\";")
                .Replace("ui.Label(\"heading\", \"Sample \" + count);", "")
                .Replace("if (canvas.Event.Kind == \"up\")", """
                    var e = canvas.Event;
                    if (e.Kind.Length > 0)
                    {
                        seen += e.Kind + ",";
                    }
                    ui.Label("heading", seen);
                    canvas.Ellipse(50, 20, 10, 10, 0xff0066ff);
                    canvas.Outline(20, 10, 35, 22, 0xff003355);
                    if (e.Kind == "drag")
                    {
                        ui.Preview(new EditorChangeSet(ui.Snapshot.Revision, ui.Snapshot.TimelineId)
                        {
                            TextChanges = [new(ui.Snapshot.Clips[0].Id, "Preview")]
                        });
                    }
                    if (e.Kind == "up")
                    """)
        };
        await using var fixture = new McpStudioFixture(project with { Scripts = [script] }, trustFixture: true);
        var studio = fixture.Studio;
        var window = studio.Window;
        await studio.OpenScriptWindowAsync("Counter");
        var session = Assert.Single(studio.ScriptWindows).Value;
        await Wait(window, () => session.Content?.GetVisualDescendants().OfType<EditorDrawingSurface>()
            .Any(canvas => canvas.Bounds.Width > 0) == true);
        var canvas = session.Content!.GetVisualDescendants().OfType<EditorDrawingSurface>().Single();
        var start = canvas.TranslatePoint(new(16, 20), window)!.Value;
        var end = canvas.TranslatePoint(new(canvas.Bounds.Width * .8, 30), window)!.Value;
        bool Seen(string name) => Label(session)?.Contains(name + ",") == true;
        string? Current() => studio.Document.Sequence.Tracks.Single().Clips.Single().Text!.Content;
        window.MouseMove(start);
        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(end);
        await Wait(window, () => Seen("drag") && Seen("focus") && Seen("down"));
        Assert.Equal("A", Current());
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        window.MouseUp(end, MouseButton.Left);
        window.MouseWheel(end, new(0, 1));
        await Wait(window, () => Seen("cancel") && Seen("wheel"));
        Assert.False(Seen("up"));
        Assert.Equal("A", Current());
        window.MouseDown(end, MouseButton.Left);
        window.MouseMove(start);
        window.MouseUp(start, MouseButton.Left);
        await Wait(window, () => Current() == "Choice 0");
        var checkpoint = studio.HistoryCheckpoint(studio.Document.TimelineId, true)!;
        await fixture.InvokeAsync("undo", new { scope = fixture.Scope, expectedEditId = checkpoint.Id });
        Assert.Equal("A", Current());
    }

    [AvaloniaFact]
    public async Task NativeExtensionRestoresAfterMissingLaunchAndDisconnectsTheWindowAndInspectorOnRevoke()
    {
        await using var fixture = new McpStudioFixture(Project());
        var studio = fixture.Studio;
        var settings = fixture.Host.DirectoryPath;
        var assembly = typeof(ExampleDesktopExtension).Assembly.Location;
        var project = studio.File!;
        var installed = Path.Combine(project.DirectoryPath, "Assets", "Editor", Path.GetFileName(assembly));
        Directory.CreateDirectory(Path.GetDirectoryName(installed)!);
        File.Copy(assembly, installed);
        project = AssetDatabase.Refresh(project);
        studio.Attach(project);
        Assert.Empty(studio.ProjectEditorAssemblies);
        Assert.Contains(project.Document.Resources, resource => resource.Extension == ".dll");
        var grant = new NanoVideo.Desktop.Playback.ScriptTrust();
        grant.Open(settings, project.Path);
        grant.Grant(true);
        studio.Attach(project);
        await studio.ProjectEditorLoading;
        Assert.True(studio.ProjectEditorAssemblies.Count == 1,
            studio.ProjectEditorError ?? string.Join(", ", studio.Document.Resources.Select(r => $"{r.Path} {r.Plugin}")));

        var menu = studio.Window.FindControl<MenuItem>("PanelMenu")!;
        static IEnumerable<MenuItem> Menus(MenuItem parent) =>
            parent.Items.OfType<MenuItem>().SelectMany(child => Menus(child).Prepend(child));
        var panel = Assert.IsType<NanoVideo.Desktop.Assets.AssetTreeView>(studio.Window.Workbench.Tools
            .Single(item => item.Panel == WorkbenchPanel.Assets).Body.Content);
        var library = Assert.Single(studio.Document.Resources, item => item.Extension == ".dll");
        var type = panel.Model.Find(library.Id)!.Children
            .Single(item => item.PluginType?.FullName == typeof(ExampleDesktopExtension).FullName);
        panel.Model.Activate(type);
        var original = Assert.Single(studio.Window.Workbench.Editors);
        Menus(menu).Single(item => Equals(item.Header, "Show")).Command!.Execute(null);
        Assert.Equal(original.Key, Assert.Single(studio.Window.Workbench.Editors).Key);
        studio.Window.Workbench.FloatEditor(original.Key);
        var context = Assert.IsType<DesktopEditorContext>(Assert.IsAssignableFrom<UserControl>(original.Value.Body.Content).DataContext);
        context.LocalState = "bounds";
        Assert.True(await studio.RequestCloseAsync(UnsavedPolicy.Discard));
        Assert.Throws<InvalidOperationException>(() => context.Snapshot());
        File.Move(installed, installed + ".bak");
        var missingHost = new StudioHost(settings);
        var missing = new StudioController(App.CreateMainWindow(), missingHost);
        missing.Attach(AssetDatabase.Refresh(project));
        missing.Window.Show();
        Assert.True(missing.Window.Workbench.IsVisible(WorkbenchPanel.Preview));
        Assert.Empty(missing.Window.Workbench.Editors);
        Assert.True(await missing.RequestCloseAsync(UnsavedPolicy.Discard));
        File.Move(installed + ".bak", installed);
        var host = new StudioHost(settings);
        var reopened = new StudioController(App.CreateMainWindow(), host);
        try
        {
            reopened.Attach(project);
            reopened.Window.Show();
            await reopened.ProjectEditorLoading;
            var workbench = reopened.Window.Workbench;
            var restored = Assert.Single(workbench.Editors);
            Assert.Equal(original.Key, restored.Key);
            var tool = Assert.IsAssignableFrom<UserControl>(restored.Value.Body.Content);
            var fresh = Assert.IsType<DesktopEditorContext>(tool.DataContext);
            Assert.Equal("bounds", fresh.LocalState);
            Assert.Contains(workbench.Capture().Floating, window => window.Content.EditorIds.Contains(restored.Key));
            var browser = Assert.IsType<NanoVideo.Desktop.Assets.AssetTreeView>(workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Assets).Body.Content);
            browser.SelectResource(reopened.Document.TimelineId);
            var section = Assert.IsType<InspectorSection>(workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Properties).Preview.Content);
            Assert.Equal(reopened.Document.TimelineId.ToString(), Assert.IsType<TextBlock>(section.Body).Text);
            var track = reopened.Document.Sequence.Tracks.Single();
            var timeline = Assert.IsType<TimelinePanel>(workbench.Tools.Single(item =>
                item.Panel == WorkbenchPanel.Timeline).Body.Content);
            Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor.Select(new(track.Id, track.Clips.Single().Id));
            reopened.Window.ShowPanel(WorkbenchPanel.Properties);
            var properties = workbench.Tools.Single(item => item.Panel == WorkbenchPanel.Properties);
            bool Drawer() => properties.Body.GetVisualDescendants().OfType<TextBlock>().Any(item => item.Name == "NativeOpacity");
            await Wait(reopened.Window, Drawer);
            MenuItem? Toggle()
            {
                var entries = properties.Body.GetVisualDescendants().OfType<Button>().Where(item => item.Name == "InspectorCardMenu")
                    .SelectMany(button => ((MenuFlyout)button.Flyout!).Items.OfType<MenuItem>());
                return entries.SingleOrDefault(item => item.Name == "InspectorRestore");
            }
            Toggle()!.Command!.Execute(null);
            await Wait(reopened.Window, () => !Drawer() && Toggle() is not null);
            Toggle()!.Command!.Execute(null);
            await Wait(reopened.Window, Drawer);
            reopened.Window.Commands.Single(command => command.Id == "Revoke").Command.Execute(null);
            await Wait(reopened.Window, () => !Drawer());
            Assert.Empty(workbench.Editors);
            Assert.Empty(reopened.ProjectEditorAssemblies);
            Assert.Throws<InvalidOperationException>(() => fresh.Snapshot());
            Assert.DoesNotContain(Menus(reopened.Window.FindControl<MenuItem>("PanelMenu")!), item => Equals(item.Header, "Show"));
        }
        finally
        {
            await reopened.RequestCloseAsync(UnsavedPolicy.Discard);
        }
    }

    private static string? Label(EditorWindowSession session) =>
        session.Content?.GetLogicalDescendants().OfType<TextBlock>().Single(item => item.Name == "heading").Text;

    private static async Task Wait(Window window, Func<bool> ready)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(12));
        while (!ready())
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            await Task.Delay(25, deadline.Token);
        }
    }
}
