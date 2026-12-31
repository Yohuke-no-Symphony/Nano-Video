using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Library;
using NanoVideo.Desktop.NodeEditor;
using NanoVideo.Desktop.Startup;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class LibraryTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nanovideo-ui-library-");

    [AvaloniaFact]
    public void SwitchingLanguagePreservesLibraryFiltersAndUsesLocalizedSearchLabels()
    {
        var original = UiLanguage.Current;
        var node = NodeCatalog.Create("Spectrum", 0, 0);
        var catalog = new LibraryCatalog(root.FullName);
        var group = catalog.SaveGroup("保存", null, new([node], []), new HashSet<Guid> { node.Id });
        var view = new LibraryView(root.FullName);
        var window = new Window { Width = 290, Height = 360, Content = view };
        try
        {
            window.Show();
            var model = Assert.IsType<LibraryViewModel>(view.DataContext);
            view.Origin.SelectedIndex = 2;
            view.Kinds.SelectedIndex = 2;
            foreach (var pack in UiLanguage.Packs)
            {
                UiLanguage.Use(pack.LanguageID);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(2, view.Origin.SelectedIndex);
                Assert.Equal(2, view.Kinds.SelectedIndex);
                Assert.Equal(pack.Strings["LibrarySearch"], view.Search.PlaceholderText);
                Assert.Equal(pack.Strings["LibraryInsertGroup"], view.UseButton.Content);
                Assert.Contains(view.Origin.GetVisualDescendants().OfType<TextBlock>(),
                    item => item.Text == pack.Strings["LibraryPersonal"]);
                Assert.Equal(pack.Strings["NodeGroup"], Assert.IsType<ListBoxItem>(view.Kinds.SelectedItem).Content);
                view.Search.Text = pack.Strings["NodeGroup"].ToLowerInvariant();
                Assert.Equal(group, Assert.Single(model.Visible));
                view.Search.Text = pack.Strings["LibraryPersonal"].ToLowerInvariant();
                Assert.Equal("保存", Assert.Single(model.Visible).Name);
                view.Search.Text = "";
            }
        }
        finally
        {
            window.Close();
            UiLanguage.Use(original);
        }
    }

    [AvaloniaFact]
    public async Task InsertionRequiresAnEditableGraphAndDoesNotChangePresets()
    {
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, new(root.FullName));
        var graph = EffectGraphs.Create(GraphKind.Generator, "舞台");
        var child = Subgraphs.Create("镜头");
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("空白") with
        {
            Graphs = [graph, child]
        });
        studio.Attach(file);
        try
        {
            window.Show();
            window.ShowPanel(WorkbenchPanel.Library);
            Dispatcher.UIThread.RunJobs();
            var panels = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
            var view = Assert.IsType<LibraryView>(panels[WorkbenchPanel.Library]);
            var assets = Assert.IsType<AssetTreeView>(panels[WorkbenchPanel.Assets]);
            var library = Assert.IsType<LibraryViewModel>(view.DataContext);
            var group = library.Visible.First(item => !item.IsTemplate);
            library.Current = group;
            Assert.False(library.CanUse);
            await library.UseAsync(group);
            Assert.Same(file.Document, studio.Document);
            studio.OpenGraphFile(graph.Id);
            Assert.True(library.CanUse);
            Assert.True(InsertSubgraph().IsEnabled);
            var preset = TransitionPresets.All.First();
            studio.OpenGraphFile(preset.Id);
            Assert.False(library.CanUse);
            Assert.False(InsertSubgraph().IsEnabled);
            await library.UseAsync(group);
            Assert.Equal(preset.Graph.Nodes, studio.CurrentGraph.Nodes);
            Assert.Same(file.Document, studio.Document);

            MenuItem InsertSubgraph()
            {
                assets.Model.Selected = assets.Model.Visible.Single(row => row.Id == child.Id);
                return assets.CreateContextMenu().Items.OfType<MenuItem>()
                    .Single(item => Equals(item.Header, "添加到节点图"));
            }
        }
        finally
        {
            studio.Attach(file);
            window.Close();
        }
    }

    [AvaloniaFact]
    public void TypeOriginAndSearchComposeInANarrowLibrary()
    {
        var catalog = new LibraryCatalog(root.FullName);
        var node = NodeCatalog.Create("Spectrum", 0, 0);
        var group = catalog.SaveGroup("我的声谱", null, new([node], []), new HashSet<Guid> { node.Id });
        var view = new LibraryView(root.FullName);
        var window = new Window { Width = 142, Height = 270, Content = view };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var model = Assert.IsType<LibraryViewModel>(view.DataContext);
            view.Origin.SelectedIndex = 2;
            view.Kinds.SelectedIndex = 2;
            view.Search.Text = "声谱";
            Assert.Equal(group, Assert.Single(model.Visible));
            Assert.True(view.DeleteButton.IsEnabled);
            view.Kinds.SelectedIndex = 1;
            Assert.True(view.EmptyHint.IsVisible);
            Assert.False(view.UseButton.IsEnabled);
            view.Origin.SelectedIndex = 1;
            view.Search.Text = "横条谱";
            var template = Assert.Single(model.Visible);
            Assert.True(template.IsTemplate && template.BuiltIn);
            Assert.True(view.UseButton.IsEnabled);
            Assert.False(view.DeleteButton.IsEnabled);
            window.UpdateLayout();
            Assert.True(view.UseButton.Bounds.Width > 72);
            Assert.InRange(view.DeleteButton.TranslatePoint(default, window)!.Value.X, 0, window.ClientSize.Width - 28);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ClickingASavedGroupAppendsFreshInstancesWithoutReplacingTheDocument()
    {
        LibraryCatalog catalog = new(root.FullName);
        var node = NodeCatalog.Create("Code", 0, 0);
        var entry = catalog.SaveGroup("个人代码组", null, new([node], []), new HashSet<Guid> { node.Id });
        var graph = NodeCatalog.Default();
        LibraryView view = new(root.FullName);
        GraphEditorView editor = new();
        editor.SetGraph(graph);
        view.SetContext(null, graph, new HashSet<Guid>());
        view.AttachDropTarget(editor);
        TaskCompletionSource<NodeGraph> updated = new();
        view.GraphChanged += result =>
        {
            editor.SetGraph(result);
            updated.SetResult(result);
        };

        Grid.SetColumn(editor, 1);
        Window window = new()
        {
            Width = 920,
            Height = 470,
            Content = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("240,*"),
                Children = { view, editor }
            }
        };

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            view.ResourcesList.SelectedItem = entry;
            window.UpdateLayout();
            Assert.True(DragDrop.GetAllowDrop(editor.Canvas));
            Assert.True(view.DeleteButton.IsEnabled);
            Assert.Equal("插入节点组", view.UseButton.Content);
            ClickUse(window, view);
            var result = await updated.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Equal(graph.Nodes.Length + 1, result.Nodes.Length);
            Assert.Contains(node.Source, result.Nodes[^1].Source);
            Assert.Contains("class ", result.Nodes[^1].Source);
            Assert.NotEqual(node.Id, result.Nodes[^1].Id);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task DropUsesTheCanvasTransformAndRetainsGraphIdentity()
    {
        LibraryCatalog catalog = new(root.FullName);
        var node = NodeCatalog.Create("Energy", 0, 0);
        var entry = catalog.SaveGroup("能量", null, new([node], []), new HashSet<Guid> { node.Id });
        var graph = NodeCatalog.Default();
        LibraryView view = new(root.FullName);
        GraphEditorView editor = new();
        editor.SetGraph(graph);
        view.SetContext(null, graph, new HashSet<Guid>());
        view.AttachDropTarget(editor);
        TaskCompletionSource<NodeGraph> updated = new();
        view.GraphChanged += value => updated.SetResult(value);
        Window window = new() { Width = 700, Height = 360, Content = editor };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var canvas = editor.Canvas;
            canvas.ZoomAt(new(245, 75), .75);
            var point = canvas.ToScreen(new(400, 110));
            using DataTransfer transfer = new();
            transfer.Add(DataTransferItem.Create(LibraryView.GroupFormat, entry));
            DragEventArgs drop = new(DragDrop.DropEvent, transfer, canvas, point, KeyModifiers.None);
            canvas.RaiseEvent(drop);
            Assert.True(drop.Handled);
            Assert.Equal(DragDropEffects.Copy, drop.DragEffects);
            var result = await updated.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Equal(400, result.Nodes[^1].X, 4);
            Assert.Equal(110, result.Nodes[^1].Y, 4);
            Assert.Equal(graph.Connections, result.Connections);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task UsingTemplateInProjectAddsOneTimelineAndKeepsOriginalHistory()
    {
        var host = new StudioHost(root.FullName);
        var source = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("最初工程"));
        var graph = EffectGraphs.Create(GraphKind.Generator, "微粒");
        var preset = new LibraryCatalog(root.FullName).SaveTemplate("微粒舞台", WithGenerator(source, graph));
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, host);
        try
        {
            window.Show();
            window.ShowPanel(WorkbenchPanel.Library);
            Dispatcher.UIThread.RunJobs();
            var view = Assert.IsType<LibraryView>(window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Library).Body.Content);
            var model = Assert.IsType<LibraryViewModel>(view.DataContext);
            var entry = model.Visible.Single(item => item == preset);
            model.Current = entry;
            Assert.Equal("从模板新建", view.UseButton.Content);
            studio.Attach(source);
            var marker = new TimelineMarker(Guid.NewGuid(), "原工程标记", .5, MarkerKind.Chapter);
            studio.Edit(studio.Document with { Width = 640, Sequence = new() { Markers = [marker] } });
            window.UpdateLayout();
            Assert.Equal("新建时间轴", view.UseButton.Content);
            view.UseButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (model.Busy)
            {
                await Task.Delay(10, timeout.Token);
            }
            studio.ConsoleModel.ShowHistory = true;
            Assert.DoesNotContain(studio.ConsoleModel.Rows, row => row.Error && row.Path == entry.Path);
            Assert.Empty(window.OwnedWindows);
            Assert.Empty(host.Settings.Recent);
            Assert.Equal(source.Path, studio.File!.Path);
            Assert.Equal(entry.Name, studio.Document.TimelineName);
            Assert.Contains(studio.Document.Graphs.Single().Graph.Nodes, n => n.Kind == "Particles");
            Assert.Single(studio.Document.Sequence.Tracks);
            Assert.Empty(studio.Document.Sequence.Markers);
            var reopened = ProjectStore.Open(source.Path).Document;
            Assert.Equal(2, reopened.Timelines.Length);
            Assert.Equal(studio.Document.TimelineId, reopened.TimelineId);
            await studio.SwitchTimelineAsync(source.Document.TimelineId);
            Assert.Empty(studio.Document.Sequence.Tracks);
            Assert.Equal(marker, Assert.Single(studio.Document.Sequence.Markers));
            Assert.Equal(640, studio.Document.Width);
            window.Commands.Single(c => c.Id == "Undo").Command.Execute(null);
            Assert.Equal(1920, studio.Document.Width);
            Assert.Empty(studio.Document.Sequence.Markers);
            Assert.Equal(2, studio.Document.Timelines.Length);
        }
        finally
        {
            studio.Attach(source);
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task DeletedTemplateReportsOneErrorToTheOwningWorkbench()
    {
        var host = new StudioHost(root.FullName);
        var source = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Source"));
        var catalog = new LibraryCatalog(root.FullName);
        var template = catalog.SaveTemplate("Template", source);
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, host);
        studio.Attach(source);
        try
        {
            window.Show();
            window.ShowPanel(WorkbenchPanel.Library);
            Dispatcher.UIThread.RunJobs();
            var view = Assert.IsType<LibraryView>(window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Library).Body.Content);
            var model = Assert.IsType<LibraryViewModel>(view.DataContext);
            model.Current = model.Visible.Single(item => item == template);
            catalog.Delete(template);
            view.UseButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (model.Busy)
            {
                await Task.Delay(10, timeout.Token);
            }
            var console = studio.ConsoleModel;
            console.ShowHistory = true;
            var entry = Assert.Single(console.Rows, row => row.Path == template.Path);
            Assert.True(entry.Error);
            Assert.Equal(1, entry.Count);
            Assert.Equal(UiLanguage.Get("LibraryMissingEntry"), entry.Message);
            Assert.DoesNotContain(view.GetVisualDescendants().OfType<TextBlock>(), block => block.Text == entry.Message);
            Assert.Empty(window.OwnedWindows);
        }
        finally
        {
            window.Close();
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        }
    }

    [AvaloniaFact]
    public async Task TemplateWithCodeRequiresApprovalBeforeImportAndNoProjectUsesTheCreationDialog()
    {
        var catalog = new LibraryCatalog(root.FullName);
        var graph = EffectGraphs.Create(GraphKind.Generator, "代码");
        graph = graph with { Graph = graph.Graph with { Nodes = [.. graph.Graph.Nodes, NodeCatalog.Create("Code", 0, 0)] } };
        var source = WithGenerator(ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("带脚本")), graph);
        var entry = catalog.SaveTemplate("动画", source);
        var model = new LibraryViewModel(catalog);
        LibraryEntry? requested = null;
        model.CreateProject = selected =>
        {
            requested = selected;
            return Task.CompletedTask;
        };
        await model.UseAsync(entry);
        Assert.Equal(entry, requested);
        requested = null;
        model.SetContext(source, graph.Graph, new HashSet<Guid>());
        var confirmed = false;
        model.ConfirmCode = () =>
        {
            confirmed = true;
            return Task.FromResult(false);
        };
        model.CreateTimeline = _ => throw new InvalidOperationException("取消后不应创建时间轴。");
        await model.UseAsync(entry);
        Assert.True(confirmed);
        Assert.Null(requested);
    }

    [AvaloniaFact]
    public async Task NewProjectFromPersonalTemplateKeepsEveryTimelineAndItsAssets()
    {
        var host = new StudioHost(root.FullName);
        var catalog = new LibraryCatalog(root.FullName);
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("原工程"));
        var path = Path.Combine(root.FullName, "环境声.wav");
        File.WriteAllBytes(path, [1, 2, 3]);
        file = AssetCatalog.Import(file, path);
        var sound = new Clip(Guid.NewGuid(), "环境声", ClipKind.Audio, 0, 3) { AssetId = file.Document.Assets[0].Id };
        var track = new Track(Guid.NewGuid(), "配音", TrackKind.Standard) { Clips = [sound] };
        file = file with { Document = file.Document with { Sequence = new() { Tracks = [track] } } };
        var next = TimelineFiles.Create(file.Document, "短版", file.Document.TimelineId) with { Width = 720 };
        var entry = catalog.SaveTemplate("双时间轴", file with { Document = next });
        var model = new NewProjectViewModel(host, file.Document, file, false, entry)
        {
            Name = "新工程", Parent = root.FullName
        };
        var created = await model.CreateAsync();
        Assert.NotNull(created);
        catalog.Delete(entry);
        var reopened = ProjectStore.Open(created.Path);
        Assert.Equal("新工程", reopened.Document.Name);
        Assert.Equal("短版", reopened.Document.TimelineName);
        Assert.Equal([1920, 720], reopened.Document.Timelines.Select(t => t.Width));
        var audio = Assert.Single(reopened.Document.Assets);
        Assert.All(reopened.Document.Timelines, timeline =>
            Assert.Equal(audio.Id, Assert.Single(Assert.Single(timeline.Sequence.Tracks).Clips).AssetId));
        Assert.StartsWith("Assets/", audio.Path);
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(AssetCatalog.Resolve(reopened, audio)));
    }

    private static ProjectFile WithGenerator(ProjectFile file, GraphAsset graph)
    {
        var clip = new Clip(Guid.NewGuid(), graph.Name, ClipKind.Effect, 0, 10)
        {
            Generator = new(Guid.NewGuid(), graph.Id)
        };
        var track = new Track(Guid.NewGuid(), "视觉", TrackKind.Standard) { Clips = [clip] };
        return file with
        {
            Document = file.Document with { Graphs = [graph], Sequence = new() { Tracks = [track] } }
        };
    }

    private static void ClickUse(Window window, LibraryView view)
    {
        var button = view.UseButton;
        var position = button.TranslatePoint(new Rect(button.Bounds.Size).Center, window)!.Value;
        window.MouseDown(position, MouseButton.Left);
        window.MouseUp(position, MouseButton.Left);
    }

    public void Dispose()
    {
        root.Delete(true);
    }
}
