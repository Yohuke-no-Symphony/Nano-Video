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
using NanoVideo.Desktop.Rigs;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class WorkbenchSplitterTests
{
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
