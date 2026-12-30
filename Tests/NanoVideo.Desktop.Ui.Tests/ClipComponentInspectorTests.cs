using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class ClipComponentInspectorTests
{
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
            window.ShowPanel(WorkbenchPanel.Effects);
            void Refresh()
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }
            Clip Current() => ClipComponents.GetClip(studio.Document.Sequence, clip.Id);
            MenuItem Item(EffectRole role)
            {
                Refresh();
                var button = window.GetVisualDescendants().OfType<Button>()
                    .First(b => b.Name == "ComponentAdd" && b.IsEffectivelyVisible);
                return Assert.IsType<MenuFlyout>(button.Flyout).Items.OfType<MenuItem>()
                    .Single(item => item.Name == "Add" + role);
            }
            Item(EffectRole.PositionMotion).Command!.Execute(null);
            var motion = Assert.Single(Current().Effects);
            Assert.Equal(EffectRole.PositionMotion, motion.Role);
            Item(EffectRole.TextMotion).Command!.Execute(null);
            Item(EffectRole.VisualEffect).Command!.Execute(null);
            Refresh();
            var slot = Current().Effects.Single(e => e.Role == EffectRole.VisualEffect);
            Assert.Equal(Guid.Empty, slot.GraphId);
            Assert.Equal(slot.Id, editor.Selection.EffectId);
            Assert.Contains(window.GetVisualDescendants().OfType<Button>(), item =>
                item.Name == "CreateComponentGraph" && item.IsEffectivelyVisible);
            var preset = VfxPresets.All[0];
            var bound = studio.SetReference(studio.Document, slot.Id, nameof(EffectInstance.GraphId), preset.Id);
            editor.Commit(_ => bound.Sequence);
            Assert.Equal(preset.Id, Current().Effects.Single(e => e.Id == slot.Id).GraphId);
            Assert.Throws<InvalidOperationException>(() => studio.SetReference(studio.Document, slot.Id,
                nameof(EffectInstance.GraphId), TransitionPresets.All[0].Id));
            var clear = studio.SetReference(studio.Document, slot.Id, nameof(EffectInstance.GraphId), null);
            editor.Commit(_ => clear.Sequence);
            Assert.False(Current().Effects.Single(e => e.Id == slot.Id).UsesGraph);
            Item(EffectRole.ContentMaterial).Command!.Execute(null);
            Assert.False(Item(EffectRole.ContentMaterial).IsEnabled);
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
