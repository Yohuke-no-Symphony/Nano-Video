using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Playback;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class InspectorWorkbenchTests
{
    [Fact]
    public void NumericV1WorkspacesKeepSurroundingPanelNumbersAndWindowGeometry()
    {
        var saved = JsonSerializer.Deserialize<WorkbenchLayout>("""
            {"Main":{"Tabs":[0,4,8,9,10],"Selected":9},
             "Floating":[{"Content":{"Tabs":[2,7],"Selected":7},"X":200,"Y":300,"Width":400,"Height":550,"Scale":2}]}
            """)!;
        Assert.True(saved.IsValid());
        var next = saved.MigrateInspector();
        Assert.True(next.IsValid());
        Assert.Equal([WorkbenchPanel.Assets, WorkbenchPanel.Timeline, WorkbenchPanel.Styles, WorkbenchPanel.Console,
            WorkbenchPanel.Source], next.Main.Tabs);
        Assert.Equal(WorkbenchPanel.Console, next.Main.Selected);
        var floating = Assert.Single(next.Floating);
        Assert.Equal([WorkbenchPanel.Graph, WorkbenchPanel.Properties], floating.Content.Tabs);
        Assert.Equal(WorkbenchPanel.Properties, floating.Content.Selected);
        Assert.Equal((200, 300, 400, 550, 2), (floating.X, floating.Y, floating.Width, floating.Height, floating.Scale));
        Assert.Same(next, next.MigrateInspector());

        var duplicate = saved with { Main = LayoutNode.Group(1, WorkbenchPanel.Properties, WorkbenchPanel.Styles) };
        var merged = duplicate.MigrateInspector();
        Assert.True(merged.IsValid());
        Assert.Equal([WorkbenchPanel.Graph], Assert.Single(merged.Floating).Content.Tabs);
        Assert.Equal(WorkbenchPanel.Properties, merged.Main.Selected);
        var activeFloating = duplicate with
        {
            Main = duplicate.Main with { Selected = WorkbenchPanel.Styles }
        };
        var preserved = activeFloating.MigrateInspector();
        Assert.Equal([WorkbenchPanel.Styles], preserved.Main.Tabs);
        Assert.Equal(WorkbenchPanel.Properties, Assert.Single(preserved.Floating).Content.Selected);
        var onlyEffects = duplicate with
        {
            Floating = [floating with { Content = LayoutNode.Group(1, WorkbenchPanel.Effects) }]
        };
        Assert.Empty(onlyEffects.MigrateInspector().Floating);
        var single = LayoutNode.Group(1, WorkbenchPanel.Styles, WorkbenchPanel.Effects, WorkbenchPanel.Properties)
            with { Selected = WorkbenchPanel.Effects };
        Assert.Equal(WorkbenchPanel.Properties, new WorkbenchLayout(single, []).MigrateInspector().Main.Selected);
    }

    [AvaloniaFact]
    public void ComponentBrowserSupportsDeepPathsSearchCollisionsAndUnavailableReasons()
    {
        string? attached = null;
        var browser = new ComponentBrowser(() =>
        [
            new("A", ["Motion", "Layers", "Pulse"], "Code", () => attached = "A", Source: "Assets/A.cs"),
            new("B", ["Motion", "Layers", "Pulse"], "Code", () => attached = "B", Source: "Assets/B.cs"),
            new("C", ["Motion", "Tint"], "Effect", () => attached = "C", Reason: "Locked")
        ]);
        var window = new Window { Content = browser };
        try
        {
            window.Show();
            browser.Open();
            Render(window);
            var list = browser.FindControl<ListBox>("Entries")!;
            void KeyPress(Key key) => browser.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });
            Assert.Equal("Motion", Assert.IsType<ComponentChoice>(list.SelectedItem).Name);
            KeyPress(Key.Right);
            Assert.Equal("Layers", Assert.IsType<ComponentChoice>(list.SelectedItem).Name);
            KeyPress(Key.Enter);
            Assert.Equal(2, list.ItemCount);
            Assert.Equal(["Assets/A.cs", "Assets/B.cs"], list.Items.OfType<ComponentChoice>().Select(item => item.Detail));
            KeyPress(Key.Back);
            KeyPress(Key.Down);
            Assert.Equal("Locked", Assert.IsType<ComponentChoice>(list.SelectedItem).Detail);
            KeyPress(Key.Enter);
            Assert.Null(attached);
            browser.FindControl<TextBox>("Query")!.Text = "B.cs";
            Render(window);
            Assert.Equal("B", Assert.Single(list.Items.OfType<ComponentChoice>()).Id);
            KeyPress(Key.Enter);
            Assert.Equal("B", attached);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ScriptDropsAndMenuCommandsTargetTheDisplayedHostAndKeepPinsIndependent()
    {
        var root = Directory.CreateTempSubdirectory("nv-inspector-hosts-");
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false, OpenScriptsExternally = false });
        var studio = new StudioController(window, host);
        static ScriptAsset Script(string name, string kind)
        {
            var id = Guid.NewGuid();
            return new(id, "Code", name, ScriptLanguage.CreateClass(kind, name, id), []) { Path = $"Assets/{name}.cs" };
        }
        var script = Script("Pulse", "Component");
        var node = Script("Node", "Code");
        var clip = new Clip(Guid.NewGuid(), "Logo", ClipKind.Shape, 0, 3) { Shape = new() };
        var group = new Track(Guid.NewGuid(), "Group", TrackKind.Group);
        var track = new Track(Guid.NewGuid(), "Main", TrackKind.Standard) { ParentId = group.Id, Clips = [clip] };
        var locked = new Track(Guid.NewGuid(), "Locked", TrackKind.Standard) { Locked = true };
        try
        {
            var file = ProjectCreationService.Create(root.FullName, new ProjectDocument("Inspector", 320, 180, new(30))
            {
                Scripts = [script, node], Sequence = new() { Tracks = [group, track, locked] }
            });
            studio.Attach(file);
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel);
            var editor = Assert.IsType<PlaybackViewModel>(
                Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline].Body.Content).DataContext).Editor;
            var main = tools[WorkbenchPanel.Properties];
            var assets = Assert.IsType<AssetTreeView>(tools[WorkbenchPanel.Assets].Body.Content);
            AssetTreeRow Row(ScriptAsset asset) => Assert.IsType<AssetTreeRow>(assets.Model.Find(asset.Id));
            Clip Current() => ClipComponents.GetClip(studio.Document.Sequence, clip.Id);
            Track Read(Track original) => studio.Document.Sequence.Tracks.Single(t => t.Id == original.Id);
            editor.Select(new(track.Id, clip.Id));
            window.ShowPanel(WorkbenchPanel.Properties);
            Render(window);
            var transform = main.Body.GetVisualDescendants().OfType<InspectorCard>().Single(c => c.Slot == "Transform");
            editor.Select(new(track.Id, clip.Id));
            Render(window);
            Assert.Same(transform, main.Body.GetVisualDescendants().OfType<InspectorCard>().Single(c => c.Slot == "Transform"));
            window.Workbench.Hide(WorkbenchPanel.Properties);
            editor.Select(new(group.Id));
            Render(window);
            Assert.Null(main.Footer.Content);
            window.ShowPanel(WorkbenchPanel.Properties);
            Render(window);
            Assert.Equal(new TimelineSelection(group.Id), Assert.IsType<Button>(main.Footer.Content).Tag);
            editor.Select(new(track.Id, clip.Id));
            Render(window);
            var original = studio.Document;
            Assert.Equal(DragDropEffects.None, Drop(main.Body, Row(node), preview: true));
            Assert.Equal(DragDropEffects.None, Drop(main.Body, Row(node), preview: true));
            Assert.Equal(DragDropEffects.None, Drop(main.Body, Row(node)));
            studio.ConsoleModel.ShowHistory = true;
            var warning = Assert.Single(studio.ConsoleModel.Rows, entry => entry.AssetId == node.Id && entry.Warning);
            Assert.Equal(1, warning.Count);
            Assert.Equal(UiLanguage.Get("InspectorScriptEntry"), warning.Message);
            var otherProject = new AssetTreeRow(script.Id, "Pulse", null) { ScriptKind = "Code" };
            Assert.Equal(DragDropEffects.None, Drop(main.Body, otherProject));
            Assert.Equal(DragDropEffects.Copy, Drop(main.Footer, Row(script), preview: true));
            Assert.Same(original, studio.Document);
            Activate(main, "Pulse");
            Render(window);
            var fromMenu = Assert.Single(Current().Components);
            Assert.Equal(script.Id, fromMenu.ScriptId);
            Assert.True(Card(main, fromMenu.Id).IsExpanded);
            var undo = Assert.IsAssignableFrom<IAsyncRelayCommand>(window.Commands.Single(c => c.Id == "Undo").Command);
            await undo.ExecuteAsync(null);
            Render(window);
            Assert.Empty(Current().Components);
            Assert.Equal(DragDropEffects.Copy, Drop(Assert.IsType<Button>(main.Footer.Content), Row(script)));
            Render(window);
            var dropped = Assert.Single(Current().Components);
            Assert.Equal((fromMenu.ScriptId, fromMenu.Enabled), (dropped.ScriptId, dropped.Enabled));
            Assert.Equal(fromMenu.Parameters, dropped.Parameters);
            MenuItem Remove(WorkbenchTool inspector)
            {
                var trigger = Card(inspector, dropped.Id).GetVisualDescendants().OfType<Button>()
                    .Single(button => button.Name == "InspectorCardMenu");
                return Assert.IsType<MenuFlyout>(trigger.Flyout).Items.OfType<MenuItem>()
                    .Single(item => item.Name == "ComponentRemove");
            }
            Assert.Empty(Read(track).Components);
            Assert.Equal(DragDropEffects.None, Drop(Card(main, dropped.Id).GetVisualDescendants()
                .OfType<AssetReferencePicker>().Single(p => p.Picker.Name == "ComponentScript"), Row(node)));
            Assert.Single(Current().Components);

            main.Body.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "InspectorPin").Command!.Execute(null);
            Render(window);
            var pin = Assert.Single(window.Workbench.Inspectors);
            var owner = Assert.IsAssignableFrom<Window>(TopLevel.GetTopLevel(pin.Body));
            Assert.True(owner.ExtendClientAreaToDecorationsHint);
            Assert.Equal(pin.Title, owner.Title);
            Assert.Single(owner.GetVisualDescendants().OfType<WindowHeader>());

            var token = TestContext.Current.CancellationToken;
            await host.Tasks.DrainAsync(token);
            var unmodified = studio.Document;
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var restricted = studio.Operations.RunAsync("Tasks.SaveProject", _ => release.Task, cancellationToken: token);
            try
            {
                Render(window);
                Assert.True(studio.Operations.IsEditingRestricted);
                foreach (var inspector in new[] { main, pin })
                {
                    Assert.False(inspector.Body.IsEffectivelyEnabled);
                    Assert.False(inspector.Footer.IsEffectivelyEnabled);
                    Assert.Equal(DragDropEffects.None, Drop(inspector.DockHost, Row(script)));
                    Activate(inspector, "AddGraph");
                    Remove(inspector).Command!.Execute(null);
                    Assert.Same(unmodified, studio.Document);
                }
            }
            finally
            {
                release.TrySetResult();
                await restricted.WaitAsync(token);
            }
            Render(window);
            foreach (var inspector in new[] { main, pin })
            {
                Assert.True(inspector.Body.IsEffectivelyEnabled);
                Assert.True(inspector.Footer.IsEffectivelyEnabled);
            }
            Card(pin, dropped.Id).IsExpanded = false;
            Assert.True(Card(main, dropped.Id).IsExpanded);
            Assert.True(Current().Components.Single().Enabled);
            editor.Select(new(group.Id));
            Render(window);
            Assert.Equal(DragDropEffects.Copy, Drop(pin.Body, Row(script)));
            Render(window);
            Assert.Equal(group.Id, editor.Selection.TrackId);
            Assert.Empty(Read(group).Components);
            Assert.Equal(2, Current().Components.Length);
            Assert.False(Card(pin, dropped.Id).IsExpanded);
            var second = Current().Components[1];
            Assert.True(Card(pin, second.Id).IsExpanded);
            Assert.Equal(DragDropEffects.Move, Reorder(Card(pin, second.Id), Card(pin, dropped.Id)));
            Render(window);
            Assert.Equal(second.Id, Current().Components[0].Id);
            Remove(pin).Command!.Execute(null);
            Render(window);
            Assert.Equal(second.Id, Assert.Single(Current().Components).Id);
            Assert.Single(window.Workbench.Inspectors);
            Assert.True(Card(pin, second.Id).IsExpanded);

            foreach (var target in new[] { group, track })
            {
                editor.Select(new(target.Id));
                Render(window);
                Activate(main, "AddGraph");
                Render(window);
                Activate(main, "AddMaterialEffect");
                Render(window);
                Assert.Equal([EffectRole.Graph, EffectRole.MaterialEffect], Read(target).Effects.Select(e => e.Role));
                var graph = Read(target).Effects[0];
                var material = Read(target).Effects[1];
                Card(main, graph.Id).IsExpanded = false;
                editor.Select(new(target.Id, null, graph.Id));
                Render(window);
                Assert.True(Card(main, graph.Id).IsExpanded);
                var selected = Card(main, graph.Id);
                selected.IsExpanded = false;
                editor.Select(new(target.Id, null, graph.Id));
                Render(window);
                Assert.Same(selected, Card(main, graph.Id));
                Assert.True(selected.IsExpanded);
                var prior = studio.Document;
                Assert.Equal(DragDropEffects.None, Reorder(Card(pin, second.Id), Card(main, graph.Id)));
                Assert.Same(prior, studio.Document);
                Assert.Equal(DragDropEffects.Move, Reorder(Card(main, graph.Id), Card(main, material.Id)));
                Render(window);
                Assert.Equal([material.Id, graph.Id], Read(target).Effects.Select(effect => effect.Id));
                Assert.Equal([graph.Id, material.Id], main.Body.GetVisualDescendants().OfType<InspectorCard>()
                    .Where(card => card.Slot == "Effect").Select(card => card.Id));
                await undo.ExecuteAsync(null);
                Render(window);
                Assert.Equal([graph.Id, material.Id], Read(target).Effects.Select(effect => effect.Id));
                Assert.Equal(DragDropEffects.Copy, Drop(main.Body, Row(script)));
                Render(window);
                Assert.Equal(script.Id, Assert.Single(Read(target).Components).ScriptId);
            }
            Activate(pin, "AddMask");
            Render(window);
            Assert.NotNull(Current().Mask);
            Assert.True(Assert.Single(pin.Body.GetVisualDescendants().OfType<InspectorCard>(), card => card.Slot == "Mask").IsExpanded);
            await undo.ExecuteAsync(null);
            Render(window);
            Assert.Null(Current().Mask);
            Assert.True(Card(pin, second.Id).IsExpanded);
            editor.Select(new(locked.Id));
            Render(window);
            Assert.False(Assert.IsType<Button>(main.Footer.Content).IsEnabled);
            Assert.Equal(DragDropEffects.None, Drop(main.Body, Row(script)));
            Assert.Empty(Read(locked).Components);
            var trust = new ScriptTrust();
            trust.Open(root.FullName, file.Path);
            Assert.False(trust.IsTrusted);
            studio.Attach(file);
        }
        finally
        {
            window.Close();
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task RejectedScriptEnableRestoresTheCheckBoxWithoutChangingTheProject()
    {
        var root = Directory.CreateTempSubdirectory("nv-inspector-dependency-");
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false, OpenScriptsExternally = false });
        var studio = new StudioController(window, host);
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Title", """
            using NanoVideo.Core.Frames;
            using NanoVideo.Core.Projects;
            using NanoVideo.Core.Scripting;
            using NanoVideo.Scripting;
            [AddComponentMenu("Title"), RequireComponent(typeof(TextContent))]
            public sealed class Title
            {
                [Output("out", "Value")] public double Value { get; private set; }
                public void Evaluate(FrameContext frame, ComponentInputs inputs) => Value = 1;
            }
            """, []) { Path = "Assets/Title.cs" };
        var component = new ScriptComponent(Guid.NewGuid(), script.Id) { Enabled = false, MissingDependency = true };
        var clip = new Clip(Guid.NewGuid(), "Logo", ClipKind.Shape, 0, 3) { Shape = new(), Components = [component] };
        var track = new Track(Guid.NewGuid(), "Main", TrackKind.Standard) { Clips = [clip] };
        try
        {
            studio.Attach(ProjectCreationService.Create(root.FullName, new ProjectDocument("MissingText", 320, 180, new(30))
            {
                Scripts = [script], Sequence = new() { Tracks = [track] }
            }));
            window.Show();
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel);
            var playback = Assert.IsType<PlaybackViewModel>(
                Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline].Body.Content).DataContext);
            playback.Editor.Select(new(track.Id, clip.Id));
            window.ShowPanel(WorkbenchPanel.Properties);
            Render(window);
            Assert.Equal(script.Id, Assert.Single(studio.CurrentComponents).ScriptId);
            var before = studio.Document;
            var card = Card(tools[WorkbenchPanel.Properties], component.Id);
            var toggle = card.GetVisualDescendants().OfType<CheckBox>().Single(box => box.Name == "ComponentEnabled");
            Assert.True(toggle.IsEffectivelyEnabled);
            Assert.False(toggle.IsChecked);
            toggle.IsChecked = true;
            toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var rejection = studio.ConsoleModel.Latest;
            Assert.NotNull(rejection);
            Assert.True(rejection.Warning);
            Assert.Equal("Timeline", rejection.Origin);
            Assert.Equal(before.TimelineId, rejection.TimelineId);
            Assert.Contains(nameof(TextContent), rejection.Message, StringComparison.Ordinal);
            Assert.Empty(playback.Status);
            Render(window);
            Assert.False(toggle.IsChecked);
            Assert.Same(before, studio.Document);
        }
        finally
        {
            window.Close();
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            root.Delete(true);
        }
    }

    private static InspectorCard Card(WorkbenchTool tool, Guid id) =>
        tool.Body.GetVisualDescendants().OfType<InspectorCard>().Single(card => card.Id == id);

    private static void Activate(WorkbenchTool tool, string id)
    {
        var button = Assert.IsType<Button>(tool.Footer.Content);
        var browser = Assert.IsType<ComponentBrowser>(Assert.IsType<Flyout>(button.Flyout).Content);
        browser.Open();
        browser.Activate(browser.Choices.Single(item => item.Id == id || item.Id.EndsWith("." + id, StringComparison.Ordinal)));
    }

    private static DragDropEffects Drop(Control target, AssetTreeRow row, bool preview = false)
    {
        using var data = new DataTransfer();
        data.Add(DataTransferItem.Create(AssetTreeView.RowFormat, row));
        DragEventArgs args = new(preview ? DragDrop.DragOverEvent : DragDrop.DropEvent, data, target, default, KeyModifiers.None);
        target.RaiseEvent(args);
        Assert.True(args.Handled);
        return args.DragEffects;
    }

    private static DragDropEffects Reorder(InspectorCard source, InspectorCard target)
    {
        using var data = new DataTransfer();
        data.Add(DataTransferItem.Create(InspectorCard.Format, source));
        DragEventArgs args = new(DragDrop.DropEvent, data, target, default, KeyModifiers.None);
        target.RaiseEvent(args);
        Assert.True(args.Handled);
        return args.DragEffects;
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        foreach (var child in window.OwnedWindows)
        {
            child.UpdateLayout();
        }
    }
}
