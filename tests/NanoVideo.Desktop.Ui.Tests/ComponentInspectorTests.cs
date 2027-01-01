using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class ComponentInspectorTests
{
    [AvaloniaFact]
    public async Task SafeModeExposesCompiledInputsAndOutputsWithoutRunningComponents()
    {
        var root = Directory.CreateTempSubdirectory("nv-component-ui-");
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false, OpenScriptsExternally = false });
        var studio = new StudioController(window, host);
        var key = Guid.NewGuid();
        var script = new ScriptAsset(key, "Code", "Pulse", ScriptLanguage.CreateClass("Component", "Pulse", key), [])
        {
            Path = "Assets/Comps/Pulse.cs"
        };
        var clock = new MusicController(Guid.NewGuid(), "Clicks") { Beats = BeatMap.Manual(120, 0, 2) };
        var clip = new Clip(Guid.NewGuid(), "Logo", ClipKind.Shape, 0, 2) { Shape = new() };
        var track = new Track(Guid.NewGuid(), "Title", TrackKind.Standard) { Clips = [clip] };
        try
        {
            var file = ProjectCreationService.Create(root.FullName, new ProjectDocument("Components", 320, 180, new(60))
            {
                Scripts = [script], Sequence = new() { Controllers = [clock], Tracks = [track] }
            });
            studio.Attach(file);
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            var assets = Assert.IsType<AssetTreeView>(tools[WorkbenchPanel.Assets]);
            editor.Select(new(track.Id, clip.Id));
            window.ShowPanel(WorkbenchPanel.Assets);
            assets.SelectScript(script.Id);
            void Render()
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }
            Render();
            var items = assets.CreateContextMenu().Items.OfType<MenuItem>().ToArray();
            Assert.DoesNotContain(items, item => Equals(item.Header, UiLanguage.Get("AddToGraph")));
            var attach = Assert.Single(items, item => Equals(item.Header, UiLanguage.Get("ComponentAttach")));
            Assert.True(attach.IsEnabled);
            attach.Command!.Execute(null);
            Render();
            ScriptComponent Current() => Assert.Single(studio.Document.Sequence.Tracks.Single().Clips.Single().Components);
            var component = Current();
            Assert.Equal(script.Id, component.ScriptId);
            Grid Input(string port) => window.GetVisualDescendants().OfType<Grid>()
                .Single(c => AutomationProperties.GetAutomationId(c) == "ComponentInput-" + port && c.IsEffectivelyVisible);
            var input = Input("gain").Children.OfType<TextBox>().Single();
            input.Text = "2.75";
            input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            Render();
            Assert.Equal(2.75, Current().Parameters["gain"].Scalar);
            var gain = Input("gain");
            gain.Children.OfType<Button>().Single(b =>
                AutomationProperties.GetName(b) == UiLanguage.Get("SequenceAddKey")).Command!.Execute(null);
            Render();
            Assert.Equal(2.75, Current().Curves.Single().Evaluate(0));
            var link = Input("energy").Children.OfType<Button>().Single(button => button.Name == "ComponentMusic");
            var menu = Assert.IsType<MenuFlyout>(link.Flyout);
            menu.Items.OfType<MenuItem>().Single(item => item.Header?.ToString()?.EndsWith(
                UiLanguage.Get("MusicPulse"), StringComparison.Ordinal) == true).Command!.Execute(null);
            Render();
            Assert.Equal(clock.Id, Current().Music["energy"].ControllerId);
            Assert.Null(editor.ComponentValue(component.Id, "scale"));
            var driven = PropertyBindings.Set(studio.Document.Sequence, new(clip.Id, "Scale"),
                [new(Guid.NewGuid(), DriverOperation.Replace) { ControllerId = component.Id, Output = "scale" }]);
            Assert.Throws<InvalidOperationException>(() => ComponentEdits.Remove(driven, clip.Id, component.Id));
            Assert.Throws<InvalidOperationException>(() => ComponentEdits.Change(driven with
            {
                Tracks = [driven.Tracks[0] with { Locked = true }]
            }, clip.Id, component.Id, current => current with { Enabled = false }));
            editor.Commit(_ => driven);
            editor.Select(new(track.Id));
            await studio.LocateConsoleAsync(new("Info", "Preview", "Pulse", AssetId: script.Id,
                TimelineId: studio.Document.TimelineId, ComponentId: component.Id, ObjectId: clip.Id), "Timeline");
            Assert.Equal(clip.Id, editor.Selection.ClipId);
            Assert.True(studio.ConsoleModel.CanReturn);
            await studio.ReturnFromConsoleAsync();
            Assert.Null(editor.Selection.ClipId);
            Assert.Equal(track.Id, editor.Selection.TrackId);
            await studio.LocateConsoleAsync(new("Error", "Preview", "Deleted", TimelineId: studio.Document.TimelineId,
                ComponentId: Guid.NewGuid(), ObjectId: clip.Id), "Timeline");
            Assert.Null(editor.Selection.ClipId);
            Assert.False(studio.ConsoleModel.CanReturn);
            Assert.True(studio.Document.Sequence.Tracks[0].Clips[0].Components[0].Enabled);
        }
        finally
        {
            window.Close();
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            root.Delete(true);
        }
    }
}
