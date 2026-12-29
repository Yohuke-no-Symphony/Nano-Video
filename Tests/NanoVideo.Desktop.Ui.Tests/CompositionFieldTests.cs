using Avalonia.Automation;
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

public sealed class CompositionFieldTests
{
    [AvaloniaFact]
    public void PinnedInstanceKeepsItsOwnValueOffsetsKeysAndDriversWhileAnotherClipIsSelected()
    {
        var root = Directory.CreateTempSubdirectory("nv-instance-ui-");
        var layer = new Clip(Guid.NewGuid(), "Square", ClipKind.Shape, 0, 2)
        {
            Shape = new(), Transform = new() { Opacity = .4 },
            Drivers = new()
            {
                ["Opacity"] =
                [
                    new(Guid.NewGuid(), DriverOperation.Multiply) { Value = .5 },
                    new(Guid.NewGuid(), DriverOperation.Add) { Value = .1 }
                ]
            }
        };
        var address = new CompositionAddress(new(layer.Id, "Opacity"));
        var sequence = new TimelineSequence { Tracks = [new(Guid.NewGuid(), "Card", TrackKind.Standard) { Clips = [layer] }] };
        var file = ProjectCreationService.Create(root.FullName, new ProjectDocument("Card", 320, 180, new(30))
        {
            Sequence = CompositionProperties.Expose(sequence, address, "Strength")
        });
        var first = new Clip(Guid.NewGuid(), "One", ClipKind.Composition, 0, 2) { CompositionId = file.Document.TimelineId };
        var second = first with { Id = Guid.NewGuid(), Name = "Two", Start = 2 };
        var track = new Track(Guid.NewGuid(), "Programme", TrackKind.Standard) { Clips = [first, second] };
        var parent = TimelineFiles.Create(file.Document, "Show") with { Sequence = new() { Tracks = [track] } };
        var project = ProjectStore.Persist(file with { Document = parent });
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, new(root.FullName));
        try
        {
            studio.Attach(project);
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            var primary = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
            editor.Select(new(track.Id, second.Id));
            Render(window);
            Assert.Contains(primary.GetVisualDescendants().OfType<TextBlock>(), block => block.Text == "Strength");
            Assert.DoesNotContain(primary.GetVisualDescendants().OfType<ComboBox>(), box => box.Name == "CompositionProperty");
            Number(primary, "CompositionValue", .6);
            Render(window);
            Clip Current() => studio.Document.Sequence.Tracks[0].Clips[1];
            CompositionOverride Local() => Assert.Single(Current().PropertyOverrides);
            Assert.Equal(.6, Local().Value!.Value.Scalar);
            Assert.Equal(second.Id, editor.Selection.ClipId);
            Assert.Single(editor.SelectedClips);
            Click(primary, "InspectorPin");
            var pin = Assert.Single(window.Workbench.Inspectors);
            editor.Select(new(track.Id, first.Id));
            Render(window);
            Click(pin.Body, "CompositionFields");
            Render(window);
            var field = Find<ComboBox>(pin.Body, "CompositionProperty");
            Assert.Equal(UiLanguage.Get("ChannelOpacity"), field.SelectedItem);
            Number(pin.Body, "CompositionOffset", .05);
            Render(window);
            Assert.Equal(.05, Local().Offset!.Value.Scalar);
            Click(pin.Body, "CompositionAddKey");
            Render(window);
            Assert.Equal(.6, Assert.Single(Local().Keys!).Value);
            var view = Assert.Single(pin.Body.GetVisualDescendants().OfType<DriverStackView>());
            var stack = Assert.IsType<DriverStackViewModel>(view.DataContext);
            Assert.Equal(new PropertyValue(.45).ToString(), stack.Result);
            stack.Steps[0].Toggle.Execute(null);
            Render(window);
            Assert.False(Assert.Single(Local().EditedDrivers).Enabled);
            Assert.Null(Local().Drivers);
            Click(pin.Body, "CompositionResetValue");
            Render(window);
            Assert.Null(Local().Value);
            Assert.NotNull(Local().Keys);
            Assert.NotNull(Local().Offset);
            Assert.True(Local().HasDrivers);
            Click(pin.Body, "CompositionResetOffset");
            Render(window);
            Click(pin.Body, "CompositionResetCurve");
            Render(window);
            Click(pin.Body, "CompositionResetDrivers");
            Render(window);
            Assert.Empty(Current().PropertyOverrides);
            Assert.Empty(studio.Document.Sequence.Tracks[0].Clips[0].PropertyOverrides);
            Assert.Equal(first.Id, editor.Selection.ClipId);
            Assert.Equal(.4, CompositionGraph.Resolve(studio.Document, Current()).Sequence.Tracks[0].Clips[0].Transform.Opacity);
            window.Workbench.CloseInspector(pin);
        }
        finally
        {
            studio.Attach(project);
            window.Close();
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public void SourceInspectorPublishesAndRenamesStablePropertyWithoutEditingTheValue()
    {
        var root = Directory.CreateTempSubdirectory("nv-public-ui-");
        var project = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Expose"));
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, new(root.FullName));
        try
        {
            studio.Attach(project);
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            var primary = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
            editor.InsertLayer(ClipKind.Shape);
            var id = editor.Selection.ClipId!.Value;
            void Publish(string name)
            {
                Render(window);
                Click(primary, "CompositionExpose");
                Render(window);
                var dialog = window.OwnedWindows.Single(w => w.Title == UiLanguage.Get("CompositionExpose"));
                var picker = Find<ComboBox>(dialog, "CompositionProperty");
                picker.SelectedItem = UiLanguage.Get("ChannelRotation");
                Find<TextBox>(dialog, "CompositionFieldName").Text = name;
                var apply = dialog.GetVisualDescendants().OfType<Button>().Single(b => b.IsDefault);
                apply.Command!.Execute(null);
                Render(window);
            }
            Publish("Angle");
            var parameter = Assert.Single(studio.Document.Sequence.Parameters);
            Assert.Equal(new CompositionAddress(new(id, "Rotation")), parameter.Address);
            Publish("Turn");
            var renamed = Assert.Single(studio.Document.Sequence.Parameters);
            Assert.Equal("Turn", renamed.Name);
            Assert.Equal(parameter.Id, renamed.Id);
            Assert.Equal(0, studio.Document.Sequence.Tracks.SelectMany(t => t.Clips).Single(c => c.Id == id).Transform.Rotation);
        }
        finally
        {
            studio.Attach(project);
            window.Close();
            root.Delete(true);
        }
    }

    private static T Find<T>(Control host, string name) where T : Control =>
        host.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);

    private static void Click(Control host, string name) => Find<Button>(host, name).Command!.Execute(null);

    private static void Number(Control host, string name, double value)
    {
        var grid = host.GetVisualDescendants().OfType<Grid>().Single(g => AutomationProperties.GetAutomationId(g) == name);
        var input = grid.GetVisualDescendants().OfType<TextBox>().Single();
        input.Text = value.ToString("R");
        input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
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
}
