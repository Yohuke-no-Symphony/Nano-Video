using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class TimelineSettingsTests
{
    [Fact]
    public void InvalidFieldsKeepTheDraftAndNeverCommitAnIncompleteEdit()
    {
        ProjectDocument? saved = null;
        var source = Source() with { Range = new(1d / 3, 2.34567890123, true) };
        var draft = new TimelineSettingsViewModel(source, updated => saved = updated);
        draft.Width = "1281";
        Reject();
        draft.Width = "1280";
        draft.Height = "0";
        Reject();
        draft.Height = "720";
        foreach (var bad in new[] { "0", "-30", "30.5", "30000/0", "60/2/1" })
        {
            draft.Rate = bad;
            Reject();
        }
        draft.Rate = "30000/1001";
        draft.Start = "3";
        foreach (var bad in new[] { "3", "0", "11", "NaN", "not a time" })
        {
            draft.End = bad;
            Reject();
        }
        draft.RevertCommand.Execute(null);
        Assert.Empty(draft.Error);
        draft.Rate = "48/1";
        draft.ApplyCommand.Execute(null);
        Assert.Equal(source with { FrameRate = new(48) }, saved);
        draft.FullTrackCommand.Execute(null);
        draft.ApplyCommand.Execute(null);
        Assert.Equal(new VideoRange(), saved!.Range);

        void Reject()
        {
            draft.ApplyCommand.Execute(null);
            Assert.NotEmpty(draft.Error);
            Assert.Null(saved);
        }
    }

    [AvaloniaFact]
    public async Task EmptySelectionMenuGearAndFileEditOneTimelineWithIndependentHistory()
    {
        var root = Directory.CreateTempSubdirectory("nv-timeline-settings-");
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false });
        var studio = new StudioController(window, host);
        var first = ProjectCreationService.Create(root.FullName, Source());
        var second = TimelineFiles.Create(first.Document, "Portrait", first.Document.TimelineId);
        var file = ProjectStore.Persist(first with { Document = second });
        try
        {
            studio.Attach(file);
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
            var panel = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
            var tree = Assert.IsType<AssetTreeView>(tools[WorkbenchPanel.Assets]);
            var tracks = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(tracks.DataContext).Editor;
            var timeline = studio.Document.TimelineId;
            var track = studio.Document.Sequence.Tracks.Single();
            editor.Select(new(track.Id, track.Clips.Single().Id));
            editor.ClearSelection();
            Render();
            var settings = Fields(panel);
            var size = Assert.Single(settings.GetVisualDescendants().OfType<VectorEditor>());
            Assert.Equal(("X", "Y"), (size.XLabel.Text, size.YLabel.Text));
            Assert.True(settings.SizeFields.WidthField.Bounds.Width > 0);
            settings.SizeFields.WidthField.Text = "1600";
            settings.RevertButton.Command!.Execute(null);
            Assert.Equal("1920", settings.SizeFields.WidthField.Text);
            Assert.False(studio.Modified);

            window.Workbench.Hide(WorkbenchPanel.Properties);
            Click(tracks, "TimelineSettings");
            Render();
            Assert.True(window.Workbench.IsVisible(WorkbenchPanel.Properties));
            Assert.NotNull(Fields(panel));
            await Execute("TimelineSettings");
            Render();
            Assert.Empty(window.OwnedWindows);
            tree.SelectResource(timeline);
            Render();
            settings = Fields(panel);
            Choose(settings.SizePresets, "1280 × 720");
            settings.SwapButton.Command!.Execute(null);
            Choose(settings.RatePresets, "30000/1001 fps");
            Assert.Equal(("720", "1280", "30000/1001"),
                (settings.SizeFields.WidthField.Text, settings.SizeFields.HeightField.Text, settings.RateField.Text));
            settings.StartField.Text = "2";
            settings.EndField.Text = "6";
            settings.Restart.IsChecked = true;
            Assert.False(studio.Modified);
            settings.ApplyButton.Command!.Execute(null);
            Assert.Equal((720, 1280, new FrameRate(30000, 1001)),
                (studio.Document.Width, studio.Document.Height, studio.Document.FrameRate));
            Assert.Equal(new VideoRange(2, 6, true), studio.Document.Range);
            Assert.Equal(first.Document.Export, studio.Document.Export);
            Render();
            Assert.True(Fields(panel).RateField.Focus());
            await Execute("Undo");
            Assert.Equal((1920, 1080, new FrameRate(60), new VideoRange()),
                (studio.Document.Width, studio.Document.Height, studio.Document.FrameRate, studio.Document.Range));
            Assert.Null(studio.Edits.Peek(timeline, true));
            await Execute("Redo");
            await Execute("Save");
            var reopened = ProjectStore.Open(file.Path).Document;
            Assert.Equal((720, 1280, new FrameRate(30000, 1001), new VideoRange(2, 6, true)),
                (reopened.Width, reopened.Height, reopened.FrameRate, reopened.Range));
            Assert.Equal(1920, TimelineFiles.Select(reopened, first.Document.TimelineId).Width);

            Render();
            Click(panel, "InspectorPin");
            Render();
            var pin = Assert.Single(window.Workbench.Inspectors);
            var stale = Fields(pin.Body);
            stale.SizeFields.WidthField.Text = "1440";
            tree.SelectResource(first.Document.TimelineId);
            Render();
            Assert.Equal(timeline, studio.Document.TimelineId);
            Assert.Empty(panel.GetVisualDescendants().OfType<TimelineSettingsView>());
            Click(panel, "TimelineOpenEdit");
            Render();
            Assert.Equal(first.Document.TimelineId, studio.Document.TimelineId);
            Assert.Equal("1920", Fields(panel).SizeFields.WidthField.Text);
            Assert.Empty(pin.Body.GetVisualDescendants().OfType<TimelineSettingsView>());
            Assert.IsType<TimelineSettingsViewModel>(stale.DataContext).ApplyCommand.Execute(null);
            Assert.Equal(1920, studio.Document.Width);
            Click(pin.Body, "TimelineOpenEdit");
            Render();
            Assert.Equal(timeline, studio.Document.TimelineId);
            Assert.Equal("720", Fields(pin.Body).SizeFields.WidthField.Text);
            studio.Edit(studio.Document with { Name = "Changed name" });
            Render();
            Assert.True(Fields(pin.Body).SizeFields.WidthField.Focus());
            await Execute("Undo");
            Assert.Equal(1920, studio.Document.Width);
            Assert.Equal("Changed name", studio.Document.Name);
            window.Workbench.CloseInspector(pin);
        }
        finally
        {
            studio.Attach(file);
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            window.Close();
            root.Delete(true);
        }

        Task Execute(string id) => Assert.IsAssignableFrom<IAsyncRelayCommand>(
            window.Commands.Single(item => item.Id == id).Command).ExecuteAsync(null);

        void Render()
        {
            Dispatcher.UIThread.RunJobs();
            foreach (var hostWindow in window.OwnedWindows.Prepend(window))
            {
                hostWindow.UpdateLayout();
                using var frame = hostWindow.CaptureRenderedFrame();
            }
        }
    }

    private static ProjectDocument Source()
    {
        var clip = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 10) { Text = new("First") };
        var track = new Track(Guid.NewGuid(), "Title", TrackKind.Standard) { Clips = [clip] };
        return ProjectDocument.CreateDefault("Movie") with
        {
            Sequence = new() { Tracks = [track] }, Export = new(true, HardwareMode.Gpu, false, HardwareMode.Cpu)
        };
    }

    private static TimelineSettingsView Fields(Control owner) =>
        Assert.Single(owner.GetVisualDescendants().OfType<TimelineSettingsView>());

    private static void Click(Control owner, string name) =>
        owner.GetVisualDescendants().OfType<Button>().Single(b => b.Name == name).Command!.Execute(null);

    private static void Choose(Button button, string label) =>
        Assert.IsType<MenuFlyout>(button.Flyout).Items.OfType<MenuItem>().Single(i => Equals(i.Header, label)).Command!.Execute(null);
}
