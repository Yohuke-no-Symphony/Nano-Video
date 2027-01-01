using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using ToggleButton = Avalonia.Controls.Primitives.ToggleButton;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class NestedTimelineInteractionTests
{
    [AvaloniaFact]
    public void AlignmentUsesRangeTrimAndSpeedAndWinsOnlyWhenNearest()
    {
        var source = Child();
        var document = TimelineFiles.Create(source, "Parent");
        var model = new PlaybackViewModel();
        model.Configure(document, 20);
        model.SetPosition(5.05);
        var editor = model.Editor;
        editor.Show(document with { Sequence = new() { Markers = [new(Guid.NewGuid(), "Target", 6.95, MarkerKind.Point)] } });
        var clip = new Clip(Guid.NewGuid(), "Layer", ClipKind.Composition, 4, 2)
        {
            CompositionId = source.TimelineId, SourceIn = 1, Speed = 2
        };
        Assert.Equal(.5, editor.AlignmentPoint(clip)!.Value.Offset);
        Assert.Null(editor.AlignmentPoint(clip with { SourceIn = 3 }));
        Assert.Null(editor.AlignmentPoint(clip with { Duration = .5 }));
        var timeline = document.Timelines.Single(item => item.Id == source.TimelineId);
        Assert.Null(editor.AlignmentPoint(timeline with { Range = new(1, 4) }));
        Assert.Null(editor.AlignmentPoint(timeline with { Range = new(5, 6) }));
        editor.Snap = true;
        Assert.Equal(4.95, editor.SnapComposition(5, 4, 2, .1, false, null, out var aligned), 8);
        Assert.Equal(6.95, aligned);
        Assert.Equal(5.05, editor.SnapComposition(5.01, 4, 2, .1, false, null, out aligned), 8);
        Assert.Null(aligned);
        Assert.Equal(5, editor.SnapComposition(5, 4, 2, .1, true, null, out _));
        editor.Snap = false;
        Assert.Equal(5, editor.SnapComposition(5, 4, 2, .1, false, null, out _));
    }

    [AvaloniaFact]
    public void DropAndMoveUseInternalPointWithoutCreatingAContinuousLink()
    {
        var child = Child();
        var track = new Track(Guid.NewGuid(), "Overlay", TrackKind.Standard);
        var other = new Track(Guid.NewGuid(), "Below", TrackKind.Standard)
        {
            Clips = [new(Guid.NewGuid(), "Base", ClipKind.Text, 12, 8) { Text = new("Test") }]
        };
        var parent = TimelineFiles.Create(child, "Parent") with { Sequence = new() { Tracks = [track, other] } };
        var model = new PlaybackViewModel();
        model.Configure(parent, 20);
        model.SetPosition(7);
        var editor = model.Editor;
        editor.Show(parent);
        editor.Edited += editor.Show;
        editor.Snap = true;
        var board = new TimelineBoard(editor);
        var window = new Window { Width = TimelineBoard.HEADER + 900, Height = 160, Content = board };
        Point At(double time) => new(TimelineBoard.HEADER + editor.Range.Pixel(time, board.Bounds.Width - TimelineBoard.HEADER), 18);
        using var transfer = new DataTransfer();
        transfer.Add(DataTransferItem.Create(AssetTreeView.RowFormat,
            new AssetTreeRow(child.TimelineId, child.TimelineName, null) { Timeline = true }));
        try
        {
            window.Show();
            using var before = Capture(window);
            var drop = new DragEventArgs(DragDrop.DropEvent, transfer, board, At(5.08), KeyModifiers.None);
            board.RaiseEvent(drop);
            Assert.Equal(DragDropEffects.Copy, drop.DragEffects);
            Assert.Equal(5, Assert.Single(editor.Sequence.Tracks[0].Clips).Start, 8);
            using var after = Capture(window);
            var x = (int)At(7).X;
            Assert.NotEqual(after.GetPixel(x - 10, 7), after.GetPixel(x, 7));
            window.MouseMove(At(7));
            Assert.Contains("Beat", Assert.IsType<string>(ToolTip.GetTip(board)));
            window.MouseDown(At(7), MouseButton.Left);
            window.MouseMove(At(12.08));
            window.MouseUp(At(12.08), MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(10, Assert.Single(editor.Sequence.Tracks[0].Clips).Start, 8);
            model.SetPosition(9);
            Assert.Equal(10, Assert.Single(editor.Sequence.Tracks[0].Clips).Start, 8);
            Assert.Same(other.Clips[0], editor.Sequence.Tracks[1].Clips[0]);
            Assert.Empty(editor.Sequence.Markers);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task DoubleClickAndBreadcrumbReturnRestoreTheExactParentInstanceAndViewport()
    {
        var root = Directory.CreateTempSubdirectory("nv-timeline-path-");
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false });
        var studio = new StudioController(window, host);
        var child = ProjectCreationService.Create(root.FullName, Child());
        var middle = Nest(child.Document, "Middle");
        var outer = Nest(middle, "Outer");
        var track = outer.Sequence.Tracks[0];
        var clip = track.Clips[0] with { Id = Guid.NewGuid(), Start = 4 };
        var outerTrack = track with { Clips = [track.Clips[0], clip] };
        var tracks = Enumerable.Range(0, 20).Select(i => new Track(Guid.NewGuid(), $"Row {i}", TrackKind.Standard)).ToArray();
        tracks[3] = outerTrack;
        var file = ProjectStore.Persist(child with { Document = outer with { Sequence = new() { Tracks = tracks } } });
        try
        {
            studio.Attach(file);
            window.Width = 1430;
            window.Show();
            var panel = Assert.IsType<TimelinePanel>(window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Timeline).Body.Content);
            var model = Assert.IsType<PlaybackViewModel>(panel.DataContext);
            var editor = model.Editor;
            await Ready();
            var board = panel.GetVisualDescendants().OfType<TimelineBoard>().Single();
            var ruler = panel.GetVisualDescendants().OfType<TimelineRuler>().Single();
            Click(window, ruler.TranslatePoint(new(model.Range.Pixel(1, ruler.Bounds.Width), 10), window)!.Value);
            var position = model.Position;
            Assert.Equal(1, position, 2);
            model.Range = model.Range.Zoom(3, 6).MoveTo(4.5);
            var view = model.Range;
            panel.ScrollOffset = 90;
            Assert.Equal(90, panel.ScrollOffset);
            await Enter(3, 6);
            Assert.Equal(middle.TimelineId, studio.Document.TimelineId);
            await Enter(0, 2);
            Assert.Equal(child.Document.TimelineId, studio.Document.TimelineId);
            Assert.Equal([outer.TimelineId, middle.TimelineId], editor.Ancestors.Select(item => item.TimelineId));
            var parent = panel.GetVisualDescendants().OfType<Button>().Single(item =>
                item.Name == "CompositionParent" && Equals(item.Tag, outer.TimelineId));
            Click(window, parent.TranslatePoint(new(6, 10), window)!.Value);
            await Ready();
            Assert.Equal(outer.TimelineId, studio.Document.TimelineId);
            Assert.Empty(editor.Ancestors);
            Assert.Equal(clip.Id, editor.Selection.ClipId);
            Assert.Equal(90, panel.ScrollOffset);
            Assert.Equal(view, model.Range);
            Assert.Equal(position, model.Position);
            Assert.False(studio.Modified);

            async Task Ready()
            {
                await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                using var frame = window.CaptureRenderedFrame();
            }

            async Task Enter(int row, double time)
            {
                var point = board.TranslatePoint(new(TimelineBoard.HEADER +
                    editor.Range.Pixel(time, board.Bounds.Width - TimelineBoard.HEADER),
                    editor.Rows[row].Top + 18 - board.Offset), window)!.Value;
                Click(window, point);
                Click(window, point);
                await Ready();
            }
        }
        finally
        {
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            window.Close();
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task SourcePickerPingsThenOpensTheChildAndMarkerInspectorUpdatesItsAlignment()
    {
        var root = Directory.CreateTempSubdirectory("nv-source-ping-");
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false });
        var studio = new StudioController(window, host);
        var child = ProjectCreationService.Create(root.FullName, Child());
        var parent = Nest(child.Document, "Parent");
        var file = ProjectStore.Persist(child with { Document = parent });
        try
        {
            studio.Attach(file);
            window.Show();
            window.ShowPanel(WorkbenchPanel.Properties);
            var tools = window.Workbench.Tools.ToDictionary(item => item.Panel, item => item.Body.Content);
            var assets = Assert.IsType<AssetTreeView>(tools[WorkbenchPanel.Assets]);
            var inspector = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
            var editor = Assert.IsType<PlaybackViewModel>(Assert.IsType<TimelinePanel>(
                tools[WorkbenchPanel.Timeline]).DataContext).Editor;
            var track = parent.Sequence.Tracks[0];
            editor.Select(new(track.Id, track.Clips[0].Id));
            using var preview = Capture(window);
            var picker = inspector.GetVisualDescendants().OfType<AssetReferencePicker>()
                .Single(item => item.Picker.Name == "InspectorCompositionSource");
            picker.BringIntoView();
            using var visible = Capture(window);
            var field = picker.GetVisualDescendants().OfType<Button>().Single(item => item.Name == "AssetPreviewField");
            var point = field.TranslatePoint(new Rect(field.Bounds.Size).Center, window)!.Value;
            // Keep both presses within the platform double-click interval, even with queued preview frames.
            window.MouseMove(point);
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Assert.True(assets.Model.Find(child.Document.TimelineId)!.IsPinged);
            Assert.Equal(parent.TimelineId, studio.Document.TimelineId);
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            Assert.Equal(child.Document.TimelineId, studio.Document.TimelineId);
            Assert.Equal(parent.TimelineId, Assert.Single(editor.Ancestors).TimelineId);
            var marker = Assert.Single(studio.Document.Sequence.Markers);
            editor.Select(new(MarkerId: marker.Id));
            using var selected = Capture(window);
            var alignment = inspector.GetVisualDescendants().OfType<CheckBox>().Single(box =>
                AutomationProperties.GetName(box) == UiLanguage.Get("CompositionAlignmentMarker"));
            Assert.True(alignment.IsChecked);
            alignment.BringIntoView();
            using var shown = Capture(window);
            Click(window, alignment.TranslatePoint(new(9, alignment.Bounds.Height / 2), window)!.Value);
            Assert.Null(studio.Document.Sequence.AlignmentMarkerId);
            Assert.True(studio.Modified);
        }
        finally
        {
            studio.Attach(file);
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            window.Close();
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task PreviewGridIsOnlyABackdropForBothPausedAndRecordedFrames()
    {
        var project = Nest(Child(), "Preview");
        var root = Directory.CreateTempSubdirectory("nv-alpha-view-");
        var token = TestContext.Current.CancellationToken;
        var window = new Window { Width = 650, Height = 374 };
        try
        {
            using var pipeline = await FramePipeline.LoadAsync(new(Path.Combine(root.FullName, "test.nvproj"), project), token);
            var model = new PlaybackViewModel();
            model.Configure(project, pipeline.Duration);
            model.Editor.Show(project);
            var view = new SkiaFrameView();
            var panel = new PreviewPanel(model, view);
            window.Content = panel;
            window.Show();
            var toggle = panel.GetVisualDescendants().OfType<ToggleButton>().Single(button => button.Name == "PreviewTransparencyGrid");
            var paused = await pipeline.EvaluatePreviewAsync(new(0, project.FrameRate), token, null, transparent: true);
            using var picture = await PlaybackFrames.PrepareAsync(
                new(pipeline, new(0, project.FrameRate), token, 0, null, null, 1, false), transparent: true);
            using var pixels = new SKBitmap(project.Width, project.Height);
            using var canvas = new SKCanvas(pixels);
            foreach (Action<SKCanvas> draw in new Action<SKCanvas>[] { paused, target => target.DrawPicture(picture) })
            {
                canvas.Clear();
                draw(canvas);
                Assert.Equal(0, pixels.GetPixel(1, 1).Alpha);
                Assert.InRange(pixels.GetPixel(80, 45).Alpha, (byte)127, (byte)129);
                view.Present(pipeline.Size, (target, _) => draw(target));
                using var plain = Capture(window);
                Assert.Equal(plain.GetPixel(70, 50), plain.GetPixel(78, 50));
                Click(window, toggle.TranslatePoint(new(12, 12), window)!.Value);
                using var grid = Capture(window);
                Assert.True(model.TransparencyGrid);
                Assert.NotEqual(grid.GetPixel(70, 50), grid.GetPixel(78, 50));
                Assert.NotEqual(plain.GetPixel(70, 50), grid.GetPixel(70, 50));
                Click(window, toggle.TranslatePoint(new(12, 12), window)!.Value);
                Assert.False(model.TransparencyGrid);
                Assert.Same(project, model.Editor.Document);
            }
            var output = await pipeline.EvaluateExportAsync(new(0, project.FrameRate), true, token);
            canvas.Clear();
            output(canvas);
            Assert.Equal(0, pixels.GetPixel(1, 1).Alpha);
            Assert.InRange(pixels.GetPixel(80, 45).Alpha, (byte)127, (byte)129);
        }
        finally
        {
            window.Close();
            root.Delete(true);
        }
    }

    private static ProjectDocument Child()
    {
        var clip = new Clip(Guid.NewGuid(), "Shape", ClipKind.Shape, 0, 8)
        {
            Shape = new() { Fill = 0x80ff0000 }, Box = new(40, 40)
        };
        var marker = new TimelineMarker(Guid.NewGuid(), "Beat", 4, MarkerKind.Point);
        var track = new Track(Guid.NewGuid(), "Shape", TrackKind.Standard) { Clips = [clip] };
        var document = new ProjectDocument("Child", 160, 90, new(30))
        {
            Sequence = new() { Tracks = [track], Markers = [marker], AlignmentMarkerId = marker.Id }, Range = new(2, 6)
        };
        return TimelineFiles.Prepare(new("", document)).Document;
    }

    private static ProjectDocument Nest(ProjectDocument child, string name)
    {
        var clip = new Clip(Guid.NewGuid(), name, ClipKind.Composition, 0, 4)
        {
            CompositionId = child.TimelineId, SourceDuration = 4
        };
        return TimelineFiles.Create(child, name) with
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), name, TrackKind.Standard) { Clips = [clip] }] }
        };
    }

    private static void Click(Window window, Point point)
    {
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static SKBitmap Capture(Window window)
    {
        using var frame = window.CaptureRenderedFrame();
        using var bytes = new MemoryStream();
        frame!.Save(bytes, PngBitmapEncoderOptions.Default);
        bytes.Position = 0;
        return SKBitmap.Decode(bytes);
    }
}
