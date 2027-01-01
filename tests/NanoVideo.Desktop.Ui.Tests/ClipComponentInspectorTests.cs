using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class ClipComponentInspectorTests
{
    private static IEnumerable<MenuItem> GraphMenu(InspectorCard card)
    {
        var trigger = card.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "InspectorCardMenu");
        return Assert.IsType<MenuFlyout>(trigger.Flyout).Items.OfType<MenuItem>();
    }

    [AvaloniaTheory]
    [InlineData(GraphKind.Vfx)]
    [InlineData(GraphKind.Generator)]
    public async Task CreatingAGraphFromACollapsedComponentBindsOnlyItsOwnSlot(GraphKind expected)
    {
        var descriptor = ComponentCatalog.Get(EffectRole.VisualEffect);
        var first = descriptor.Create(Guid.NewGuid());
        var second = expected == GraphKind.Generator
            ? new EffectInstance(Guid.NewGuid(), Guid.NewGuid())
            : descriptor.Create(Guid.NewGuid());
        var clip = expected == GraphKind.Generator
            ? new Clip(Guid.NewGuid(), "Missing", ClipKind.Effect, 0, 3) { Generator = second, Effects = [first] }
            : new Clip(Guid.NewGuid(), "Picture", ClipKind.Shape, 0, 3) { Shape = new(), Effects = [first, second] };
        var track = new Track(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] };
        await using var app = new McpStudioFixture(new ProjectDocument("Create", 320, 180, new(30))
        {
            Sequence = new() { Tracks = [track] }
        });
        app.Host.Configure(app.Host.Settings with { AutoRefreshAssets = false });
        var studio = app.Studio;
        var window = studio.Window;
        var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
        var editor = Assert.IsType<PlaybackViewModel>(Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]).DataContext).Editor;
        var inspector = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
        window.ShowPanel(WorkbenchPanel.Properties);
        editor.Select(new(track.Id, clip.Id));
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var card = inspector.GetVisualDescendants().OfType<InspectorCard>().Single(item => item.Id == second.Id);
        Assert.DoesNotContain(card.GetVisualDescendants().OfType<Button>(), item => item.Name == "CreateComponentGraph");
        card.IsExpanded = false;
        var create = Assert.Single(GraphMenu(card), item => item.Name == "ComponentCreateGraph");
        var before = studio.Document;
        create.Command!.Execute(null);
        Assert.Single(window.OwnedWindows.OfType<NameDialog>()).Close(false);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        Assert.Same(before, studio.Document);
        create.Command!.Execute(null);
        var dialog = Assert.Single(window.OwnedWindows.OfType<NameDialog>());
        dialog.Model.Text = "Separate";
        dialog.Close(true);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        var graph = Assert.Single(studio.Document.Graphs);
        Assert.Equal(expected, graph.Kind);
        Assert.Equal("Separate", graph.Name);
        var saved = ProjectStore.Open(studio.File!.Path).Document;
        Assert.Equal(graph.Id, Assert.Single(saved.Graphs).Id);
        var effects = TimelineProperties.Instances(Assert.Single(saved.Sequence.Tracks));
        Assert.Equal(Guid.Empty, effects.Single(item => item.Id == first.Id).GraphId);
        Assert.Equal(graph.Id, effects.Single(item => item.Id == second.Id).GraphId);
    }

    [AvaloniaFact]
    public async Task LockedAndRetiredMenusCannotEditAndCollapsedEffectsKeepTheirOwnCommands()
    {
        var motion = ComponentCatalog.Get(EffectRole.PositionMotion);
        var first = motion.Create(Guid.NewGuid()) with { Duration = 1 };
        var second = motion.Create(Guid.NewGuid()) with { Duration = 2 };
        var clip = new Clip(Guid.NewGuid(), "Card", ClipKind.Shape, 0, 3)
        {
            Shape = new(), Effects = [first, second],
            Curves = [new("Opacity", [new(0, .75)])]
        };
        var group = new Track(Guid.NewGuid(), "Locked group", TrackKind.Group) { Locked = true };
        var track = new Track(Guid.NewGuid(), "Picture", TrackKind.Standard) { ParentId = group.Id, Clips = [clip] };
        await using var app = new McpStudioFixture(new ProjectDocument("Actions", 320, 180, new(30))
        {
            Sequence = new() { Tracks = [group, track] }
        });
        var studio = app.Studio;
        var tools = studio.Window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
        var editor = Assert.IsType<PlaybackViewModel>(Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]).DataContext).Editor;
        var inspector = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
        var selection = new TimelineSelection(track.Id, clip.Id);
        studio.Window.ShowPanel(WorkbenchPanel.Properties);
        editor.Select(selection);
        void Render()
        {
            Dispatcher.UIThread.RunJobs();
            studio.Window.UpdateLayout();
        }
        static MenuItem[] Items(Button trigger) => Assert.IsType<MenuFlyout>(trigger.Flyout).Items.OfType<MenuItem>().ToArray();
        MenuItem Header(string name) => Items(inspector.GetVisualDescendants().OfType<Button>()
            .Single(button => button.Name == "InspectorMenu")).Single(item => item.Name == name);
        InspectorCard Card() => inspector.GetVisualDescendants().OfType<InspectorCard>().Single(card => card.Id == first.Id);
        Button Trigger() => Card().GetVisualDescendants().OfType<Button>().Single(button => button.Name == "InspectorCardMenu");
        EffectInstance[] Effects() => ClipComponents.GetClip(studio.Document.Sequence, clip.Id).Effects;
        Render();
        var locked = studio.Document;
        Assert.False(Trigger().IsEffectivelyEnabled);
        var remove = Items(Trigger()).Single(item => item.Name == "SequenceRemoveEffect");
        Assert.False(remove.IsEnabled);
        remove.Command!.Execute(null);
        Assert.Same(locked, studio.Document);
        Header("SequenceUnlock").Command!.Execute(null);
        Render();
        Assert.False(studio.Document.Sequence.Tracks.Single(item => item.Id == group.Id).Locked);
        Assert.True(Trigger().IsEffectivelyEnabled);
        var stale = Items(Trigger()).Single(item => item.Name == "SequenceRemoveEffect");
        var before = studio.Document;
        editor.Select(selection with { Property = nameof(ClipTransform.Opacity), KeyTime = 0 });
        Render();
        stale.Command!.Execute(null);
        Assert.Same(before, studio.Document);
        Header("SequenceReturn").Command!.Execute(null);
        Render();
        Assert.Equal(selection, editor.Selection);
        Assert.DoesNotContain(inspector.GetVisualDescendants().OfType<Button>(),
            button => Equals(button.Content, UiLanguage.Get("SequenceExtend")));
        Card().IsExpanded = false;
        Items(Trigger()).Single(item => item.Name == "SequenceExtend").Command!.Execute(null);
        Render();
        Assert.False(Card().IsExpanded);
        Assert.Null(Effects().Single(item => item.Id == first.Id).Duration);
        Assert.Equal(2, Effects().Single(item => item.Id == second.Id).Duration);
        Assert.DoesNotContain(Items(Trigger()), item => item.Name == "SequenceExtend");
        Items(Trigger()).Single(item => item.Name == "SequenceRemoveEffect").Command!.Execute(null);
        Render();
        Assert.Equal(second.Id, Assert.Single(Effects()).Id);
    }

    [AvaloniaFact]
    public async Task BuiltInSlotsAndMotionUseTheSameTimelineAndAssetReferences()
    {
        var root = Directory.CreateTempSubdirectory("nv-builtins-");
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false });
        var studio = new StudioController(window, host);
        var clip = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 3) { Text = new("Component") };
        var track = new Track(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] };
        var project = new ProjectDocument("Slots", 320, 180, new(30)) { Sequence = new() { Tracks = [track] } };
        try
        {
            studio.Attach(ProjectCreationService.Create(root.FullName, project));
            window.Show();
            var panel = Assert.IsType<TimelinePanel>(window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Timeline).Body.Content);
            var editor = Assert.IsType<PlaybackViewModel>(panel.DataContext).Editor;
            editor.Select(new(track.Id, clip.Id));
            window.ShowPanel(WorkbenchPanel.Properties);
            void Refresh()
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }
            Clip Current() => ClipComponents.GetClip(studio.Document.Sequence, clip.Id);
            ComponentChoice Item(EffectRole role)
            {
                Refresh();
                var button = window.GetVisualDescendants().OfType<Button>()
                    .First(b => b.Name == "ComponentAdd" && b.IsEffectivelyVisible);
                var browser = Assert.IsType<ComponentBrowser>(Assert.IsType<Flyout>(button.Flyout).Content);
                browser.Open();
                return browser.Choices.Single(item => item.Id == "Add" + role);
            }
            Item(EffectRole.PositionMotion).Attach!.Invoke();
            var motion = Assert.Single(Current().Effects);
            Assert.Equal(EffectRole.PositionMotion, motion.Role);
            Item(EffectRole.TextMotion).Attach!.Invoke();
            Item(EffectRole.VisualEffect).Attach!.Invoke();
            Refresh();
            var slot = Current().Effects.Single(e => e.Role == EffectRole.VisualEffect);
            Assert.Equal(Guid.Empty, slot.GraphId);
            Assert.Equal(slot.Id, editor.Selection.EffectId);
            InspectorCard SlotCard() => window.GetVisualDescendants().OfType<InspectorCard>()
                .Single(card => card.Id == slot.Id && card.Slot == "Effect");
            var create = Assert.Single(GraphMenu(SlotCard()), item => item.Name == "ComponentCreateGraph");
            Assert.True(create.IsEnabled);
            var preset = VfxPresets.All[0];
            var bound = studio.SetReference(studio.Document, slot.Id, nameof(EffectInstance.GraphId), preset.Id);
            editor.Commit(_ => bound.Sequence);
            Refresh();
            Assert.DoesNotContain(GraphMenu(SlotCard()), item => item.Name == "ComponentCreateGraph");
            create.Command!.Execute(null);
            Assert.Empty(window.OwnedWindows.OfType<NameDialog>());
            Assert.Equal(preset.Id, Current().Effects.Single(e => e.Id == slot.Id).GraphId);
            Assert.Throws<InvalidOperationException>(() => studio.SetReference(studio.Document, slot.Id,
                nameof(EffectInstance.GraphId), TransitionPresets.All[0].Id));
            var clear = studio.SetReference(studio.Document, slot.Id, nameof(EffectInstance.GraphId), null);
            editor.Commit(_ => clear.Sequence);
            Assert.False(Current().Effects.Single(e => e.Id == slot.Id).UsesGraph);
            Item(EffectRole.ContentMaterial).Attach!.Invoke();
            Assert.False(Item(EffectRole.ContentMaterial).Available);
            var selection = new TimelineSelection(track.Id, clip.Id, motion.Id, Property: "Offset");
            var row = new TimelineRow(track, 0, 0, false, Current(), motion, "Offset");
            editor.RevealChannel(row);
            editor.SetVectorChannel(editor.Rows.Single(r => r.Selection == selection), new(8, 9), false);
            Assert.Equal(new Vector2(8, 9), Current().Effects.Single(e => e.Id == motion.Id).VectorParameters["Offset"]);
            editor.SetVectorChannel(editor.Rows.Single(r => r.Selection == selection), new(15, 9), true);
            Assert.True(Current().Effects.Single(e => e.Id == motion.Id).Curves.Single().IsVector);
            editor.PlaceGraph(TransitionPresets.All[0], track.Id, clip.End, new(null, TransitionPresets.All[0].Id, [],
                clip.Id, Edge: EffectRole.Exit));
            var exit = Current().Effects.Single(e => e.Role == EffectRole.Exit);
            var exitRow = editor.Rows.Single(r => r.Effect?.Id == exit.Id && r.Property is null);
            Assert.Equal(clip.End, exitRow.Start + exitRow.Duration(editor.End));
            Assert.Empty(editor.Document.Sequence.Tracks[0].Transitions);
            editor.InsertLayer(ClipKind.Empty, track.Id, clip.End);
            var empty = editor.Document.Sequence.Tracks.Single().Clips.Last();
            Assert.Equal(ClipKind.Empty, empty.Kind);
            editor.PlaceGraph(preset, track.Id, empty.Start, new(null, preset.Id, [], empty.Id));
            Assert.True(ClipComponents.GetClip(editor.Document.Sequence, empty.Id).HasPicture);
        }
        finally
        {
            window.Close();
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            root.Delete(true);
        }
    }
}
