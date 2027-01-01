using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class LayerToolbarTests
{
    [Fact]
    public void OnlyLegacyStudioSessionsGainTheToolbarAndHidingItSurvivesReopen()
    {
        var root = Directory.CreateTempSubdirectory("nv-toolbar-layout-");
        try
        {
            var store = new WorkbenchLayoutStore(root.FullName, 0);
            var path = Path.Combine(root.FullName, "session-0.json");
            var main = WorkbenchLayout.Studio.Main;
            var row = main.Children[0];
            var assets = LayoutNode.Group(.19, WorkbenchPanel.Assets, WorkbenchPanel.Library) with { Selected = WorkbenchPanel.Library };
            row = row with { Children = [assets, .. row.Children.Skip(1)] };
            var legacy = new WorkbenchLayout(main with { Children = [row, main.Children[1]] }, []);
            WorkbenchLayoutStore.Write(path, legacy);
            var left = store.ReadSession().Main.Children[0].Children[0];
            Assert.True(left.Vertical);
            Assert.Equal(WorkbenchPanel.Library, left.Children[0].Selected);
            Assert.Equal(WorkbenchPanel.Toolbar, left.Children[1].Selected);

            store.SaveSession(legacy);
            Assert.Equal(WorkbenchPanel.Library, store.ReadSession().Main.Children[0].Children[0].Selected);
            WorkbenchLayoutStore.Write(path, new WorkbenchLayout(assets, []));
            Assert.Equal(WorkbenchPanel.Library, store.ReadSession().Main.Selected);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task ToolbarStaysBelowAssetsAndEditsTheSameTimelineWhenFloatedAndDocked()
    {
        var root = Directory.CreateTempSubdirectory("nv-layer-toolbar-");
        var original = UiLanguage.Current;
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false });
        var studio = new StudioController(window, host);
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Toolbar"));
        try
        {
            studio.Attach(file);
            window.Show();
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            var workbench = window.Workbench;
            var tools = workbench.Tools.ToDictionary(item => item.Panel);
            var toolbar = Assert.IsType<LayerToolbar>(tools[WorkbenchPanel.Toolbar].Body.Content);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline].Body.Content);
            Assert.Same(timeline.DataContext, toolbar.DataContext);
            var buttons = new[] { toolbar.AddTextLayer, toolbar.AddShapeLayer };
            foreach (var pack in UiLanguage.Packs)
            {
                UiLanguage.Use(pack.LanguageID);
                foreach (var size in new[] { new Size(1440, 900), new Size(1030, 800), new Size(window.MinWidth, window.MinHeight) })
                {
                    window.Width = size.Width;
                    window.Height = size.Height;
                    Render(window);
                    var assets = tools[WorkbenchPanel.Assets].Body;
                    var top = assets.TranslatePoint(new Point(0, assets.Bounds.Height), window)!.Value;
                    var bottom = timeline.TranslatePoint(default, window)!.Value.Y;
                    Assert.Equal(UiLanguage.Get("Panel.Toolbar"), tools[WorkbenchPanel.Toolbar].Title);
                    foreach (var button in buttons)
                    {
                        var point = button.TranslatePoint(default, window)!.Value;
                        Assert.True(button.IsEffectivelyVisible && button.Bounds.Width >= 24 && button.Bounds.Height >= 24);
                        Assert.InRange(point.X, top.X, top.X + assets.Bounds.Width - button.Bounds.Width);
                        Assert.InRange(point.Y, top.Y, bottom - button.Bounds.Height);
                        var label = UiLanguage.Get(button == toolbar.AddTextLayer ? "NewTextLayer" : "NewShapeLayer");
                        Assert.Equal(label, ToolTip.GetTip(button));
                        Assert.Equal(label, AutomationProperties.GetName(button));
                        var text = Assert.Single(button.GetVisualDescendants().OfType<TextBlock>());
                        Assert.Equal(size.Width != window.MinWidth, text.IsEffectivelyVisible);
                        if (size.Width == 1030)
                        {
                            Assert.Equal(UiLanguage.Get(button == toolbar.AddTextLayer ? "LayerText" : "LayerShape"), text.Text);
                        }
                    }
                }
            }
            Click(toolbar.AddTextLayer);
            Assert.Equal(ClipKind.Text, studio.Document.Sequence.Tracks.First().Clips.Single().Kind);
            workbench.Float(WorkbenchPanel.Toolbar);
            Render(window);
            Assert.NotSame(window, TopLevel.GetTopLevel(toolbar));
            Click(toolbar.AddShapeLayer);
            Assert.Equal(ClipKind.Shape, studio.Document.Sequence.Tracks.First().Clips.Single().Kind);
            await Assert.IsAssignableFrom<IAsyncRelayCommand>(window.Commands.Single(c => c.Id == "Undo").Command).ExecuteAsync(null);
            Assert.Equal(ClipKind.Text, studio.Document.Sequence.Tracks.First().Clips.Single().Kind);
            workbench.Dock(WorkbenchPanel.Toolbar);
            Render(window);
            Assert.Same(window, TopLevel.GetTopLevel(toolbar));
            workbench.Hide(WorkbenchPanel.Toolbar);
            workbench.Apply(workbench.Capture());
            Assert.False(workbench.IsVisible(WorkbenchPanel.Toolbar));
            window.ShowPanel(WorkbenchPanel.Toolbar);
            Render(window);
            Assert.Same(window, TopLevel.GetTopLevel(toolbar));
            Assert.NotSame(tools[WorkbenchPanel.Toolbar].Owner, tools[WorkbenchPanel.Assets].Owner);
        }
        finally
        {
            studio.Attach(file);
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            window.Close();
            UiLanguage.Use(original);
            root.Delete(true);
        }
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        foreach (var host in window.OwnedWindows.Prepend(window))
        {
            host.UpdateLayout();
            using var frame = host.CaptureRenderedFrame();
        }
    }

    private static void Click(Button button)
    {
        var host = Assert.IsAssignableFrom<Window>(TopLevel.GetTopLevel(button));
        var center = button.TranslatePoint(new Rect(button.Bounds.Size).Center, host)!.Value;
        host.MouseDown(center, MouseButton.Left);
        host.MouseUp(center, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }
}
