using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dock.Controls.ProportionalStackPanel;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Rigs;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using Track = NanoVideo.Core.Projects.Track;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class WorkbenchSplitterTests
{
    [AvaloniaFact]
    public void ProjectDividerRestoresAcrossModesWindowsAndNarrowDocks()
    {
        var directory = Directory.CreateTempSubdirectory("nv-columns-");
        var state = new WorkbenchStateStore(directory.FullName);
        var view = new AssetTreeView(state);
        view.Model.SetContext(ProjectDocument.CreateDefault("Assets"), null);
        view.Model.TwoColumns = true;
        var window = new Window { Width = 560, Height = 480, Content = view };
        state.Track(window);
        try
        {
            window.Show();
            Layout(window);
            var before = view.Folders.Bounds.Width;
            Drag(window, view.FolderDivider, 100);
            var preferred = view.Folders.Bounds.Width;
            Assert.True(preferred >= before + 90);
            Assert.Equal(preferred, state.AssetTreeWidth);
            view.Model.TwoColumns = false;
            Layout(window);
            Assert.Equal(0, view.Tree.Bounds.Left);
            view.Model.TwoColumns = true;
            window.Width = 255;
            Layout(window);
            Assert.True(view.Folders.Bounds.Width < preferred);
            Assert.True(view.Tree.Bounds.Width >= 80);
            Assert.Equal(preferred, state.AssetTreeWidth);
            window.Width = 560;
            Layout(window);
            Assert.Equal(preferred, view.Folders.Bounds.Width);
            window.Close();
            var restored = new WorkbenchStateStore(directory.FullName);
            Assert.Equal(preferred, restored.AssetTreeWidth);
            Assert.Null(restored.TimelineHeaderWidth);
        }
        finally
        {
            window.Close();
            directory.Delete(true);
        }
    }

    [AvaloniaFact]
    public void TimelineDividerKeepsTrackButtonsClipsAndRulerOnTheSameCoordinates()
    {
        var directory = Directory.CreateTempSubdirectory("nv-timeline-columns-");
        var state = new WorkbenchStateStore(directory.FullName);
        var model = new PlaybackViewModel();
        var clip = new Clip(Guid.NewGuid(), "Image", ClipKind.Image, 32, 5) { AssetId = Guid.NewGuid() };
        var track = new Track(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] };
        var document = ProjectDocument.CreateDefault("Timeline") with { Sequence = new() { Tracks = [track] } };
        model.Configure(document, 100);
        model.Editor.Show(document);
        var panel = new TimelinePanel(model, state);
        var window = new Window { Width = 860, Height = 260, Content = panel };
        state.Track(window);
        try
        {
            window.Show();
            Layout(window);
            var ruler = panel.GetVisualDescendants().OfType<TimelineRuler>().Single();
            var board = panel.GetVisualDescendants().OfType<TimelineBoard>().Single();
            var initial = board.HeaderWidth;
            Drag(window, panel.TrackDivider, 110);
            Assert.InRange(board.HeaderWidth - initial, 108, 112);
            Assert.Equal(board.HeaderWidth, ruler.TranslatePoint(default, board)!.Value.X);
            Assert.Equal(board.Bounds.Width - board.HeaderWidth, ruler.Bounds.Width);
            Assert.Equal(panel.TrackDivider.Bounds.Left, state.TimelineHeaderWidth);
            Assert.Equal(track.Id, board.ReferenceAt(new(board.HeaderWidth - 120, 19)));
            var time = model.Range.Pixel(34, ruler.Bounds.Width);
            var point = board.TranslatePoint(new(board.HeaderWidth + time, 19), window)!.Value;
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Assert.Equal(clip.Id, model.Editor.Selection.ClipId);
            state.TimelineHeaderWidth = 250;
            Layout(window);
            Assert.Equal(250, panel.TrackDivider.Bounds.Left);
            Assert.Equal(board.HeaderWidth, ruler.TranslatePoint(default, board)!.Value.X);
        }
        finally
        {
            window.Close();
            directory.Delete(true);
        }
    }

    private static void Drag(Window window, WorkbenchSplitter divider, int delta)
    {
        AssertLine(divider, false);
        var start = divider.TranslatePoint(new(3, divider.Bounds.Height / 2), window)!.Value;
        var end = start + new Vector(delta, 0);
        window.MouseMove(start);
        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(end);
        window.MouseUp(end, MouseButton.Left);
        Layout(window);
    }

    [AvaloniaFact]
    public void RigDividerResizesFromItsTransparentEdgeAndFollowsLayoutAndTheme()
    {
        var editor = new RigEditorWindow();
        var window = new Window { Width = 960, Height = 650, Content = editor };
        try
        {
            window.Show();
            var divider = editor.FindControl<WorkbenchSplitter>("DetailDivider")!;
            var preview = editor.FindControl<Grid>("Preview")!;
            foreach (var horizontal in new[] { false, true })
            {
                window.Width = horizontal ? 540 : 960;
                window.RequestedThemeVariant = horizontal ? ThemeVariant.Light : ThemeVariant.Dark;
                window.MouseMove(new Point(10, 10));
                Layout(window);
                Assert.Equal(horizontal ? GridResizeDirection.Rows : GridResizeDirection.Columns, divider.ResizeDirection);
                var line = AssertLine(divider, horizontal);
                var palette = new WorkbenchPalette(divider);
                Assert.Equal(palette.Border.ToString(), line.Background?.ToString());
                var size = divider.Bounds.Size;
                var edge = horizontal ? new Point(size.Width / 2, 1) : new Point(1, size.Height / 2);
                var start = divider.TranslatePoint(edge, window)!.Value;
                var end = start + (horizontal ? new Vector(0, 32) : new Vector(32, 0));
                var before = preview.Bounds;
                window.MouseMove(start);
                Assert.Equal(palette.Muted.ToString(), line.Background?.ToString());
                window.MouseDown(start, MouseButton.Left);
                Assert.Equal(palette.Accent.ToString(), line.Background?.ToString());
                window.MouseMove(end);
                window.MouseUp(end, MouseButton.Left);
                Layout(window);
                Assert.Equal(size, divider.Bounds.Size);
                Assert.True(horizontal ? preview.Bounds.Height > before.Height + 25 : preview.Bounds.Width > before.Width + 25);
            }
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void DockSplittersShareTheLineAndRetainResizePreview()
    {
        var window = App.CreateMainWindow();
        try
        {
            window.Show();
            Layout(window);
            var grips = window.GetVisualDescendants().OfType<ProportionalStackPanelSplitter>()
                .Where(grip => grip.IsEffectivelyVisible).ToArray();
            Assert.Contains(grips, grip => grip.Bounds.Width > grip.Bounds.Height);
            Assert.Contains(grips, grip => grip.Bounds.Width < grip.Bounds.Height);
            foreach (var grip in grips)
            {
                Assert.True(grip.PreviewResize);
                AssertLine(grip, grip.Bounds.Width > grip.Bounds.Height);
            }
        }
        finally
        {
            window.Close();
        }
    }

    private static Border AssertLine(Thumb grip, bool horizontal)
    {
        var line = grip.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "PART_Divider");
        Assert.Equal(horizontal ? new Size(grip.Bounds.Width, 1) : new Size(1, grip.Bounds.Height), line.Bounds.Size);
        Assert.InRange(((Vector)(line.Bounds.Center - new Rect(grip.Bounds.Size).Center)).Length, 0, .5);
        return line;
    }

    private static void Layout(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }
}
