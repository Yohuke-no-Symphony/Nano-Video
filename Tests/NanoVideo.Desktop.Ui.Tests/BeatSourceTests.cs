using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class BeatSourceTests
{
    [AvaloniaFact]
    public async Task MenuSelectsTrackWhilePausedAndResetsWhenSwitchingTimelines()
    {
        var directory = Directory.CreateTempSubdirectory();
        var window = App.CreateMainWindow();
        var host = new StudioHost(directory.FullName);
        var studio = new StudioController(window, host);
        try
        {
            var path = Path.Combine(directory.FullName, "events.nvasset");
            File.WriteAllText(path, """{"TypeId":"NanoVideo.EventScore","Data":{"DurationSeconds":12,"TrackNames":[],"Notes":[],"BarCount":6,"Tempos":[{"Tick":0,"MicrosecondsPerQuarter":750000.0}],"Meters":[{"Tick":0,"Numerator":3,"Denominator":4}]}}""");
            var score = new ProjectAsset(Guid.NewGuid(), AssetKind.Midi, path);
            var first = new Clip(Guid.NewGuid(), "A", ClipKind.Midi, 0, 5) { AssetId = score.Id };
            var second = first with { Id = Guid.NewGuid(), Name = "B", Speed = 2 };
            var a = new Track(Guid.NewGuid(), "慢", TrackKind.Standard) { Clips = [first] };
            var b = new Track(Guid.NewGuid(), "快", TrackKind.Standard) { Clips = [second] };
            var visual = new Track(Guid.NewGuid(), "画面", TrackKind.Standard)
            {
                Clips = [new(Guid.NewGuid(), "底色", ClipKind.Shape, 0, 5) { Shape = new() }]
            };
            var project = new ProjectDocument("节拍", 320, 180, new(30))
            {
                Assets = [score], Sequence = new() { Tracks = [visual, a, b] }, Range = new(.5, 4)
            };
            var file = FixtureMedia.Create(directory.FullName, project);
            var other = file.Document.TimelineId;
            file = file with { Document = TimelineFiles.Create(file.Document, "副本", other) };
            window.Width = 1280;
            window.Show();
            studio.Attach(file);
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var panel = window.GetVisualDescendants().OfType<TimelinePanel>().Single();
            var model = Assert.IsType<PlaybackViewModel>(panel.DataContext);
            var source = panel.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "BeatSource");
            var text = panel.GetVisualDescendants().OfType<TextBlock>().Single(item => item.Name == "TimelineBeat");
            Assert.True(source.IsEffectivelyVisible);
            Assert.Empty(text.Text!);
            var selected = model.BeatTracks.Single(track => track.Name == "快");
            Choose(selected.Id);
            Assert.Equal(selected.Id, model.BeatTrackId);
            Assert.Contains("160 BPM", text.Text);
            Assert.StartsWith("1.2", text.Text);
            model.Seek(1);
            Assert.StartsWith("2.2", text.Text);
            Choose(null);
            Assert.Empty(text.Text!);
            Choose(selected.Id);
            await studio.SwitchTimelineAsync(other);
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            Assert.Null(model.BeatTrackId);
            Assert.Empty(text.Text!);

            void Choose(Guid? id)
            {
                var point = source.TranslatePoint(new Rect(source.Bounds.Size).Center, window)!.Value;
                window.MouseMove(point);
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                var menu = Assert.IsType<MenuFlyout>(source.Flyout);
                Assert.True(menu.IsOpen);
                Assert.Equal(3, menu.Items.Count);
                var item = menu.Items.OfType<MenuItem>().Single(entry => Equals(entry.Tag, id));
                item.Command!.Execute(null);
                menu.Hide();
                Dispatcher.UIThread.RunJobs();
            }
        }
        finally
        {
            window.Close();
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            directory.Delete(true);
        }
    }
}
