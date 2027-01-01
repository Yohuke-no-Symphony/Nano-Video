using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class ComponentHeaderTests
{
    private static MenuItem[] Items(InspectorCard card)
    {
        var trigger = card.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "InspectorCardMenu");
        return Assert.IsType<MenuFlyout>(trigger.Flyout).Items.OfType<MenuItem>().ToArray();
    }

    private static CheckBox Switch(InspectorCard card) =>
        Assert.IsType<CheckBox>(card.FindControl<ContentControl>("Switch")!.Content);

    private static void Click(Window window, Control control)
    {
        var position = control.TranslatePoint(new Rect(control.Bounds.Size).Center, window)!.Value;
        window.MouseMove(position);
        window.MouseDown(position, MouseButton.Left);
        window.MouseUp(position, MouseButton.Left);
    }

    private static async Task CheckHistory(McpStudioFixture app, Action edit, Action before, Action after)
    {
        var window = app.Studio.Window;
        string Snapshot() => JsonSerializer.Serialize(app.Studio.Document.Sequence);
        Task Execute(string id) => Assert.IsAssignableFrom<IAsyncRelayCommand>(
            window.Commands.Single(command => command.Id == id).Command).ExecuteAsync(null);

        var original = Snapshot();
        edit();
        after();
        var changed = Snapshot();
        Assert.NotEqual(original, changed);
        await Execute("Undo");
        before();
        Assert.Equal(original, Snapshot());
        await Execute("Redo");
        after();
        Assert.Equal(changed, Snapshot());
    }

    [AvaloniaFact]
    public async Task HeaderKeepsToggleFoldAndMenuIndependentAndMovesStayInSyncWithTimeline()
    {
        var motion = ComponentCatalog.Get(EffectRole.PositionMotion);
        var first = motion.Create(Guid.NewGuid());
        var second = motion.Create(Guid.NewGuid());
        var clip = new Clip(Guid.NewGuid(), "Shape", ClipKind.Shape, 0, 3)
        {
            Shape = new(), Mask = new() { Feather = 11 }, Effects = [first, second],
            Curves = [new("MaskFeather", [new(0, 11), new(1, 16)])]
        };
        var track = new Track(Guid.NewGuid(), "Layers", TrackKind.Standard) { Clips = [clip] };
        await using var app = new McpStudioFixture(new ProjectDocument("Stack", 240, 160, new(30))
        {
            Sequence = new() { Tracks = [track] }
        });
        var studio = app.Studio;
        var window = studio.Window;
        window.Height = 960;
        var panels = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
        var editor = Assert.IsType<PlaybackViewModel>(Assert.IsType<TimelinePanel>(panels[WorkbenchPanel.Timeline]).DataContext).Editor;
        var inspector = Assert.IsType<ScrollViewer>(panels[WorkbenchPanel.Properties]);
        window.ShowPanel(WorkbenchPanel.Properties);
        editor.Select(new(track.Id, clip.Id));
        if (!editor.IsExpanded(track.Id))
        {
            editor.ToggleExpanded(track.Id);
        }
        Clip Current() => ClipComponents.GetClip(studio.Document.Sequence, clip.Id);
        InspectorCard[] Cards()
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            return inspector.GetVisualDescendants().OfType<InspectorCard>().ToArray();
        }
        static MenuItem Move(InspectorCard card, string direction) =>
            Items(card).Single(item => item.Name == "InspectorMove" + direction);
        void CheckMask(bool enabled)
        {
            var mask = Cards().Single(c => c.Slot == "Mask");
            Assert.False(mask.IsExpanded);
            Assert.Equal(enabled, Switch(mask).IsChecked);
            Assert.Equal(!enabled, Current().Mask!.Disabled);
            Assert.Equal(11, Current().Mask!.Feather);
            Assert.Equal(clip.Curves, Current().Curves);
        }
        void CheckContent(bool enabled)
        {
            Assert.Equal(enabled, Switch(Cards().Single(c => c.Slot == "Content")).IsChecked);
            Assert.Equal(!enabled, Current().ContentDisabled);
            Assert.NotNull(Current().Shape);
        }
        void CheckMotion(bool enabled)
        {
            Assert.Equal(enabled, Switch(Cards().Single(c => c.Id == first.Id)).IsChecked);
            var motion = Current().Effects.Single(e => e.Id == first.Id);
            Assert.Equal(enabled, motion.Enabled);
            Assert.Equal(first.VectorParameters, motion.VectorParameters);
        }
        void AssertEffects(params Guid[] ids)
        {
            Assert.Equal(ids, Cards().Where(card => card.Slot == "Effect").Select(card => card.Id));
            Assert.Equal(ids, editor.Rows.Where(row => row.Effect is not null && row.Property is null)
                .Select(row => row.Effect!.Id));
            Assert.Equal(ids.Reverse(), Current().Effects.Select(effect => effect.Id));
        }
        foreach (var card in Cards())
        {
            card.IsExpanded = false;
        }
        var cards = Cards();
        Assert.Equal(["Transform", "Content", "Mask", "Effect", "Effect"], cards.Select(card => card.Slot));
        Assert.DoesNotContain(cards[0].GetVisualDescendants(), v => v is CheckBox);
        Assert.Contains(Items(cards[0]), item => item.Name == "SequenceAddTransform");
        Assert.DoesNotContain(Items(cards[0]), item => item.Name == "InspectorMoveDown");
        Assert.False(Move(cards[1], "Up").IsEnabled);
        Assert.False(Move(cards[^1], "Down").IsEnabled);
        foreach (var card in cards.Skip(1))
        {
            Assert.Equal(cards[0].Bounds.Height, card.Bounds.Height);
            var check = Assert.Single(card.GetVisualDescendants().OfType<CheckBox>());
            var caption = card.FindControl<TextBlock>("Caption")!;
            Assert.True(check.TranslatePoint(default, card)!.Value.X < caption.TranslatePoint(default, card)!.Value.X);
            Assert.Single(card.FindControl<StackPanel>("Actions")!.Children);
        }
        await CheckHistory(app, () => Click(window, Switch(Cards()[2])), () => CheckMask(true), () => CheckMask(false));
        await CheckHistory(app, () => Click(window, Switch(Cards()[2])), () => CheckMask(false), () => CheckMask(true));
        Assert.Equal(clip.Mask, Current().Mask);
        await CheckHistory(app, () => Click(window, Switch(Cards()[1])), () => CheckContent(true), () => CheckContent(false));
        Click(window, Switch(Cards()[1]));
        CheckContent(true);
        await CheckHistory(app, () => Click(window, Switch(Cards()[^1])), () => CheckMotion(true), () => CheckMotion(false));
        Click(window, Cards()[2].FindControl<TextBlock>("Caption")!);
        Assert.True(Cards()[2].IsExpanded);
        Cards()[2].IsExpanded = false;
        await CheckHistory(app, () => Move(Cards()[2], "Up").Command!.Execute(null),
            () => Assert.Equal(["Transform", "Content", "Mask", "Effect", "Effect"], Cards().Select(c => c.Slot)),
            () => Assert.Equal(["Transform", "Mask", "Content", "Effect", "Effect"], Cards().Select(c => c.Slot)));
        AssertEffects(second.Id, first.Id);
        await CheckHistory(app, () => Move(Cards()[^1], "Up").Command!.Execute(null),
            () => AssertEffects(second.Id, first.Id), () => AssertEffects(first.Id, second.Id));
        editor.Commit(s => TimelineProperties.ReorderEffect(s, clip.Id, first.Id, second.Id));
        AssertEffects(second.Id, first.Id);
        await CheckHistory(app, () => Items(Cards()[1]).Single(item => item.Name == "ComponentRemove").Command!.Execute(null),
            () => CheckMask(true), () =>
            {
                Assert.DoesNotContain(Cards(), c => c.Slot == "Mask");
                Assert.Null(Current().Mask);
            });
        await CheckHistory(app, () => Items(Cards()[^1]).Single(item => item.Name == "SequenceRemoveEffect").Command!.Execute(null),
            () => CheckMotion(false), () => AssertEffects(second.Id));
        await CheckHistory(app, () => Items(Cards()[1]).Single(item => item.Name == "ComponentRemoveContent").Command!.Execute(null),
            () => CheckContent(true), () =>
            {
                Assert.Equal(ClipKind.Empty, Current().Kind);
                Assert.Null(Cards()[1].FindControl<ContentControl>("Switch")!.Content);
            });
    }

    [AvaloniaFact]
    public async Task TimelineHeaderAndCardDropsShareCrossStagePlacementWithoutChangingRenderOrder()
    {
        var motion = ComponentCatalog.Get(EffectRole.PositionMotion).Create(Guid.NewGuid());
        var material = ComponentCatalog.Get(EffectRole.MaterialEffect).Create(Guid.NewGuid());
        var clip = new Clip(Guid.NewGuid(), "Shape", ClipKind.Shape, 0, 4)
        {
            Shape = new(), Effects = [motion, material]
        };
        var track = new Track(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] };
        await using var app = new McpStudioFixture(new ProjectDocument("Stack", 240, 160, new(30))
        {
            Sequence = new() { Tracks = [track] }
        });
        var window = app.Studio.Window;
        window.Height = 960;
        var tools = window.Workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
        var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
        var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
        window.ShowPanel(WorkbenchPanel.Timeline);
        window.ShowPanel(WorkbenchPanel.Properties);
        editor.Select(new(track.Id, clip.Id));
        if (!editor.IsExpanded(track.Id))
        {
            editor.ToggleExpanded(track.Id);
        }
        InspectorCard[] Cards()
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var panel = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
            return panel.GetVisualDescendants().OfType<InspectorCard>().Where(c => c.Slot == "Effect").ToArray();
        }
        void Check(Guid first, Guid second)
        {
            Assert.Equal([first, second], Cards().Select(card => card.Id));
            Assert.Equal([first, second], editor.Rows.Where(r => r.Effect != null && r.Property == null)
                .Select(r => r.Effect!.Id));
            Assert.Equal([motion.Id, material.Id], editor.Sequence.Tracks.Single().Clips.Single().Effects.Select(e => e.Id));
        }

        Check(material.Id, motion.Id);
        var board = timeline.GetVisualDescendants().OfType<TimelineBoard>().Single();
        Point Center(Guid id)
        {
            var row = editor.Rows.Single(r => r.Effect?.Id == id && r.Property is null);
            return board.TranslatePoint(new(110, row.Top + row.Height / 2), window)!.Value;
        }
        var from = Center(motion.Id);
        var to = Center(material.Id);
        await CheckHistory(app, () =>
        {
            window.MouseMove(from);
            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(to);
            window.MouseUp(to, MouseButton.Left);
        }, () => Check(material.Id, motion.Id), () => Check(motion.Id, material.Id));

        var cards = Cards();
        using var data = new DataTransfer();
        data.Add(DataTransferItem.Create(InspectorCard.Format, cards[0]));
        var target = cards[1];
        var end = new Point(10, target.Bounds.Height - 2);
        target.RaiseEvent(new DragEventArgs(DragDrop.DragOverEvent, data, target, end, KeyModifiers.None));
        var marker = target.FindControl<Border>("Insertion")!;
        Assert.True(marker.IsVisible);
        Assert.Equal(Avalonia.Layout.VerticalAlignment.Bottom, marker.VerticalAlignment);
        await CheckHistory(app,
            () => target.RaiseEvent(new DragEventArgs(DragDrop.DropEvent, data, target, end, KeyModifiers.None)),
            () => Check(motion.Id, material.Id), () => Check(material.Id, motion.Id));
    }

    [AvaloniaFact]
    public async Task TrackScriptHeadersUndoAndRedoByInstanceWithValuesAndCurves()
    {
        var id = Guid.NewGuid();
        var script = new ScriptAsset(id, "Code", "Pulse", ScriptLanguage.CreateClass("Component", "Pulse", id), [])
        {
            Path = "Assets/Pulse.cs"
        };
        var first = new ScriptComponent(Guid.NewGuid(), id) { Parameters = new() { ["gain"] = new(1.5) } };
        var second = new ScriptComponent(Guid.NewGuid(), id)
        {
            Parameters = new() { ["gain"] = new(3) }, Curves = [new("gain", [new(0, 2), new(1, 4)])]
        };
        var track = new Track(Guid.NewGuid(), "Group", TrackKind.Group) { Components = [first, second] };
        await using var app = new McpStudioFixture(new ProjectDocument("Scripts", 240, 160, new(30))
        {
            Scripts = [script], Sequence = new() { Tracks = [track] }
        });
        var window = app.Studio.Window;
        window.Height = 960;
        var tools = window.Workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
        var inspector = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
        var editor = Assert.IsType<PlaybackViewModel>(Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]).DataContext).Editor;
        window.ShowPanel(WorkbenchPanel.Properties);
        editor.Select(new(track.Id));
        InspectorCard[] Cards()
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            return inspector.GetVisualDescendants().OfType<InspectorCard>().ToArray();
        }
        InspectorCard Second() => Cards().Single(card => card.Id == second.Id);
        void Check(bool enabled, params Guid[] ids)
        {
            var cards = Cards();
            Assert.Equal("Transform", cards[0].Slot);
            Assert.Equal(ids, cards.Skip(1).Select(card => card.Id));
            var components = app.Studio.Document.Sequence.Tracks.Single().Components;
            Assert.Equal(ids, components.Select(c => c.Id));
            Assert.Equal(1.5, components.Single(c => c.Id == first.Id).Parameters["gain"].Scalar);
            if (ids.Contains(second.Id))
            {
                var item = components.Single(c => c.Id == second.Id);
                Assert.Equal(enabled, Switch(Second()).IsChecked);
                Assert.Equal(enabled, item.Enabled);
                Assert.Equal(3, item.Parameters["gain"].Scalar);
                Assert.Equal(4, Assert.Single(item.Curves).Evaluate(1));
            }
        }
        foreach (var card in Cards())
        {
            card.IsExpanded = false;
        }
        await CheckHistory(app, () => Items(Second()).Single(i => i.Name == "InspectorMoveUp").Command!.Execute(null),
            () => Check(true, first.Id, second.Id), () => Check(true, second.Id, first.Id));
        await CheckHistory(app, () => Click(window, Switch(Second())),
            () => Check(true, second.Id, first.Id), () => Check(false, second.Id, first.Id));
        await CheckHistory(app, () => Items(Second()).Single(i => i.Name == "ComponentRemove").Command!.Execute(null),
            () => Check(false, second.Id, first.Id), () => Check(false, first.Id));
    }
}
