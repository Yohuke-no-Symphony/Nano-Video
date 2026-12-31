using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Rigs;
using NanoVideo.Desktop.Startup;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class RigSharedWindowTests
{
    [AvaloniaFact]
    public async Task ProjectDoubleClickOpensTheActionSheetWithoutEnteringTestPose()
    {
        await using var app = new McpStudioFixture();
        var studio = app.Studio;
        var window = studio.Window;
        await studio.ResourceCommandAsync("NewRig", null);
        var rig = Assert.Single(studio.RigEditors).Value;
        await studio.ResourceCommandAsync("NewRigAnimator", rig.Draft.Id);
        var action = Assert.Single(studio.MotionEditors).Value.State!.AnimationId;
        window.ShowPanel(WorkbenchPanel.Assets);
        var project = Assert.IsType<AssetTreeView>(window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Assets).Body.Content);
        project.Model.TwoColumns = false;
        project.SelectResource(action);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var cell = Assert.IsType<ListBoxItem>(project.Tree.ContainerFromItem(project.Model.Find(action)!));
        var point = cell.TranslatePoint(new Rect(cell.Bounds.Size).Center, window)!.Value;
        for (var i = 0; i < 2; i++)
        {
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
        }
        await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        Assert.False(rig.TestMode || rig.HasPreview);
        var tab = window.Workbench.Editors[$"motion:{action:N}"];
        Assert.Same(studio.MotionEditors[action], Assert.IsType<RigActionView>(tab.Body.Content).DataContext);
    }

    [AvaloniaFact]
    public async Task ActionsShareTheFloatingEditorAndKeepIndependentKeysUntilClose()
    {
        await using var app = new McpStudioFixture();
        var studio = app.Studio;
        var bench = studio.Window.Workbench;
        await studio.ResourceCommandAsync("NewRig", null);
        var rig = Assert.Single(studio.RigEditors).Value;
        var rotation = RigChannels.Rotation(rig.Bone.Id);
        await studio.ResourceCommandAsync("NewRigAnimation", rig.Draft.Id);
        var first = Assert.Single(studio.MotionEditors).Value;
        var key = $"motion:{first.Draft.Id:N}";
        var tab = bench.Editors[key];
        first.SelectChannel(rotation);
        first.KeyX = 45;
        first.SetKey();
        bench.FloatEditor(key);
        Dispatcher.UIThread.RunJobs();
        var floating = Assert.IsType<FloatingWorkbenchWindow>(TopLevel.GetTopLevel(tab.Body));

        await studio.ResourceCommandAsync("NewRigAnimation", rig.Draft.Id);
        Dispatcher.UIThread.RunJobs();
        var second = studio.MotionEditors.Values.Single(vm => vm != first);
        Assert.False(bench.Editors.ContainsKey(key));
        Assert.Same(tab, bench.Editors[$"motion:{second.Draft.Id:N}"]);
        Assert.Same(floating, TopLevel.GetTopLevel(tab.Body));
        Assert.Equal(UiLanguage.Get("RigAction.Title"), floating.Title);
        second.SelectChannel(rotation);
        second.KeyX = 20;
        second.SetKey();
        await studio.ResourceCommandAsync("Open", first.Draft.Id);
        Assert.Same(tab, bench.Editors[key]);
        Assert.Same(first, Assert.IsType<RigActionView>(tab.Body.Content).DataContext);
        Assert.Equal(45, first.KeyX);
        first.Undo();
        Assert.False(first.Dirty);
        Assert.Equal(20, second.KeyX);
        Assert.True(second.CanUndo);
        first.Redo();
        Assert.False(bench.CloseEditor(key));
        await AnswerAsync(studio.Window, 2, 3);
        Assert.True(first.Dirty && second.Dirty);
        Assert.False(bench.CloseEditor(key));
        await AnswerAsync(studio.Window, 2, 2);
        Assert.True(first.IsDisposed && second.IsDisposed);
        Assert.Empty(studio.MotionEditors);
        Assert.False(rig.IsDisposed);
    }

    [AvaloniaFact]
    public async Task RigSwitchKeepsTheFloatingToolAndCancelPreservesBothDrafts()
    {
        await using var app = new McpStudioFixture();
        var studio = app.Studio;
        var window = studio.Window;
        var bench = window.Workbench;
        await studio.ResourceCommandAsync("NewRig", null);
        var first = Assert.Single(studio.RigEditors).Value;
        var original = first.BoneName;
        first.BoneName = "First edit";
        var (key, tool) = Assert.Single(bench.Editors);
        var menu = tool.DockHost.ContextMenu!;
        void Run(string command) => menu.Items.OfType<MenuItem>()
            .Single(item => Equals(item.Header, UiLanguage.Get(command))).Command!.Execute(null);
        Run("Float");
        Dispatcher.UIThread.RunJobs();
        var floating = Assert.IsType<FloatingWorkbenchWindow>(TopLevel.GetTopLevel(tool.Body));
        Assert.Equal(UiLanguage.Get("Rig.Title"), floating.Title);
        Assert.Equal(first.DraftName, Assert.IsType<RigEditorWindow>(tool.Body.Content).FindControl<TextBlock>("RigFileName")!.Text);

        await studio.ResourceCommandAsync("NewRig", null);
        Dispatcher.UIThread.RunJobs();
        var second = studio.RigEditors.Values.Single(vm => vm != first);
        second.BoneName = "Second edit";
        var nextKey = $"rig:{second.Draft.Id:N}";
        Assert.Same(tool, Assert.Single(bench.Editors).Value);
        Assert.Equal(nextKey, tool.EditorId);
        var secondView = Assert.IsType<RigEditorWindow>(tool.Body.Content);
        Assert.Same(second, secondView.DataContext);
        Assert.NotEqual(first.DraftName, second.DraftName);
        Assert.Equal(second.DraftName, secondView.FindControl<TextBlock>("RigFileName")!.Text);
        Assert.Same(floating, TopLevel.GetTopLevel(tool.Body));
        Assert.Equal(UiLanguage.Get("Rig.Title"), floating.Title);
        Assert.Equal(tool.Title, floating.Title);
        var layout = bench.Capture();
        Assert.DoesNotContain(key, layout.EditorIds);
        Assert.Contains(layout.Floating, detached => detached.Content.EditorIds.Contains(nextKey));
        Run("Dock");
        Dispatcher.UIThread.RunJobs();
        Assert.Same(window, TopLevel.GetTopLevel(tool.Body));

        await studio.ResourceCommandAsync("Open", first.Draft.Id);
        Dispatcher.UIThread.RunJobs();
        Assert.Same(tool, bench.Editors[key]);
        var view = Assert.IsType<RigEditorWindow>(tool.Body.Content);
        Assert.Same(first, view.DataContext);
        Assert.Equal(first.DraftName, view.FindControl<TextBlock>("RigFileName")!.Text);
        Assert.True(view.FindControl<RigCanvas>("RigCanvas")!.Focus());
        window.Commands.Single(command => command.Id == "Undo").Command.Execute(null);
        Assert.Equal(original, first.BoneName);
        Assert.Equal("Second edit", second.BoneName);
        first.Redo();
        Run("Close");
        await AnswerAsync(window, 2, 3);
        Assert.Same(tool, Assert.Single(bench.Editors).Value);
        Assert.Equal("First edit", first.BoneName);
        Assert.Equal("Second edit", second.BoneName);
        Assert.All(studio.RigEditors.Values, vm => Assert.True(vm.Dirty && vm.CanUndo && !vm.IsDisposed));
        Assert.False(bench.CloseEditor(tool.EditorId!));
        await AnswerAsync(window, 2, 2);
        Assert.Empty(bench.Editors);
        Assert.Empty(studio.RigEditors);
        Assert.True(first.IsDisposed && second.IsDisposed);
    }

    [AvaloniaFact]
    public async Task ControllersShareOneToolAndClosingItLeavesTheActionAndRigOpen()
    {
        await using var app = new McpStudioFixture();
        var studio = app.Studio;
        var bench = studio.Window.Workbench;
        await studio.ResourceCommandAsync("NewRig", null);
        var rig = Assert.Single(studio.RigEditors).Value;
        await studio.ResourceCommandAsync("NewRigAnimator", rig.Draft.Id);
        var first = Assert.Single(studio.MotionEditors).Value;
        var key = $"motion:{first.Draft.Id:N}";
        var tool = bench.Editors[key];
        first.LayerName = "First layer";
        await studio.ResourceCommandAsync("NewRigAnimator", rig.Draft.Id);
        var second = studio.MotionEditors.Values.Single(vm => vm != first);
        second.LayerName = "Second layer";
        Assert.False(bench.Editors.ContainsKey(key));
        Assert.Same(tool, bench.Editors[$"motion:{second.Draft.Id:N}"]);
        Assert.Equal(UiLanguage.Get("RigAnimator.Title"), tool.Title);
        Assert.Same(second, Assert.IsType<RigAnimatorWindow>(tool.Body.Content).DataContext);

        var actionId = first.State!.AnimationId;
        await studio.ResourceCommandAsync("EditMotion", actionId);
        var action = studio.MotionEditors[actionId];
        var actionTool = bench.Editors[$"motion:{actionId:N}"];
        Assert.Same(action, Assert.IsType<RigActionView>(actionTool.Body.Content).DataContext);
        Assert.Equal(UiLanguage.Get("RigAction.Title"), actionTool.Title);
        await studio.ResourceCommandAsync("Open", first.Draft.Id);
        Assert.Same(tool, bench.Editors[key]);
        Assert.Same(first, Assert.IsType<RigAnimatorWindow>(tool.Body.Content).DataContext);
        Assert.Equal("First layer", first.LayerName);
        first.Undo();
        Assert.False(first.Dirty);
        Assert.Equal("Second layer", second.LayerName);
        Assert.True(second.CanUndo);
        first.Redo();
        Assert.False(bench.CloseEditor(key));
        await AnswerAsync(studio.Window, 2, 2);
        Assert.True(first.IsDisposed && second.IsDisposed);
        Assert.False(rig.IsDisposed || action.IsDisposed);
        Assert.Same(action, Assert.Single(studio.MotionEditors).Value);
        Assert.Same(actionTool, bench.Editors[$"motion:{actionId:N}"]);
        Assert.Same(rig, Assert.Single(studio.RigEditors).Value);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RestoringTheActiveRigRetainsOnlyViewPreferencesForTheOtherRig(bool legacyTabs)
    {
        await using var app = new McpStudioFixture();
        var studio = app.Studio;
        await studio.ResourceCommandAsync("NewRig", null);
        var first = Assert.Single(studio.RigEditors).Value;
        first.Zoom = 1.75;
        first.BoneName = "Discarded";
        await studio.ResourceCommandAsync("NewRig", null);
        var second = studio.RigEditors.Values.Single(vm => vm != first);
        second.Zoom = 2.5;
        var file = studio.File!;
        await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        Assert.True(await studio.RequestCloseAsync(UnsavedPolicy.Discard));
        if (legacyTabs)
        {
            var path = Assert.Single(Directory.GetFiles(Path.Combine(app.Host.DirectoryPath, "Layouts", "Editors"), "*.json"));
            var saved = EditorWorkspace.Read(path);
            var hidden = $"rig:{first.Draft.Id:N}";
            saved.Remember(hidden, saved.Recall("closed:" + hidden, null));
            saved.Remember("closed:" + hidden, null);
            var main = LayoutNode.Group(1, WorkbenchPanel.Preview) with
            {
                Selected = null,
                Editors = [new(hidden, 1, false), new($"rig:{second.Draft.Id:N}", 2, true)]
            };
            WorkbenchLayoutStore.Write(path, saved with { Layout = new(main, []) });
        }
        var reopened = new StudioController(App.CreateMainWindow(), app.Host);
        reopened.Attach(file);
        reopened.Window.Show();
        await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        var tool = Assert.Single(reopened.Window.Workbench.Editors).Value;
        Assert.Equal($"rig:{second.Draft.Id:N}", tool.EditorId);
        Assert.Equal(2.5, reopened.RigEditors[second.Draft.Id].Zoom);
        await reopened.ResourceCommandAsync("Open", first.Draft.Id);
        var restored = reopened.RigEditors[first.Draft.Id];
        Assert.Same(tool, Assert.Single(reopened.Window.Workbench.Editors).Value);
        Assert.Equal(1.75, restored.Zoom);
        Assert.NotEqual("Discarded", restored.BoneName);
        Assert.False(restored.Dirty || restored.CanUndo);
    }

    private static async Task AnswerAsync(Window window, params int[] choices)
    {
        foreach (var choice in choices)
        {
            Dispatcher.UIThread.RunJobs();
            Assert.Single(window.OwnedWindows).Close(choice);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        }
    }
}
