using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using VisualMusic.Application.Library;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Graph;
using VisualMusic.Core.Projects;
using VisualMusic.Desktop.Library;
using VisualMusic.Desktop.NodeEditor;
using VisualMusic.Graph;

namespace VisualMusic.Desktop.Ui.Tests;

public sealed class LibraryTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("visual-music-ui-library-");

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
            Assert.Contains(model.Visible, item => item.BuiltIn && item.IsTemplate);
            Assert.False(view.DeleteButton.IsEnabled);
            window.UpdateLayout();
            Assert.Equal("从模板新建", view.UseButton.Content);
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
    public void TemplateRequestsASeparateProjectAndPreservesOriginalBindings()
    {
        LibraryCatalog catalog = new(root.FullName);
        var source = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("最初工程"));
        var entry = catalog.SaveTemplate("个人模板", source);
        LibraryView view = new(root.FullName);
        view.SetContext(source, NodeCatalog.Default(), new HashSet<Guid>());
        ProjectDocument? requested = null;
        view.TemplateRequested += template => requested = template;
        Window window = new() { Width = 260, Height = 420, Content = view };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            view.ResourcesList.SelectedItem = entry;
            window.UpdateLayout();
            Assert.Equal("从模板新建", view.UseButton.Content);
            ClickUse(window, view);
            Assert.Equal(entry, view.RequestedTemplate);
            Assert.Equal(entry.Name, requested?.Name);
            Assert.Equal("最初工程", source.Document.Name);
        }
        finally
        {
            window.Close();
        }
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
