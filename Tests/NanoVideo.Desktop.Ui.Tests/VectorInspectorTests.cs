using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class VectorInspectorTests
{
    [AvaloniaFact]
    public void InsertingPositionKeyPreservesOtherAxisAndEditsTangentsIndependently()
    {
        var before = new AnimationCurve("Position",
        [
            new(0, new Vector2(0, 0)) { InterpolationY = InterpolationKind.Smooth },
            new(2, new Vector2(100, 100))
        ]);
        var clip = new Clip(Guid.NewGuid(), "位置", ClipKind.Shape, 0, 3) { Curves = [before], Shape = new() };
        var track = new Track(Guid.NewGuid(), "画面", TrackKind.Standard) { Clips = [clip] };
        var project = ProjectDocument.CreateDefault("轨道") with { Sequence = new() { Tracks = [track] } };
        var playback = new PlaybackViewModel();
        playback.Configure(project, 3);
        var editor = playback.Editor;
        editor.Show(project);
        editor.Edited += editor.Show;
        playback.SetPosition(1);
        editor.SetVectorChannel(new(track, 0, 0, false, clip, Property: "Position"), new(120, 50), false);
        var row = Assert.Single(editor.Rows, item => item.Property == "Position");
        var after = row.Curve!;
        Assert.Equal(3, after.Keys.Length);
        Assert.Equal(15.625, after.EvaluateVector(.5).Y, 8);
        Assert.Equal(new Vector2(120, 50), after.EvaluateVector(1));
        var key = after.Keys[1];
        editor.EditKey(row, 1, key.WithComponent(0, key.Component(0) with { Interpolation = InterpolationKind.Step }));
        var edited = editor.Channel(editor.Selection)!.Curve!;
        Assert.Equal(120, edited.EvaluateVector(1.5).X);
        Assert.Equal(before.EvaluateVector(1.5).Y, edited.EvaluateVector(1.5).Y, 8);
    }

    [AvaloniaTheory]
    [InlineData(320)]
    [InlineData(190)]
    public void AxisDragPreviewsAndCommitsOnceAndEscapeRestoresText(int width)
    {
        var x = new TextBox { Text = "1.2500" };
        var y = new TextBox { Text = "27" };
        var editor = new VectorEditor(x, y, .25);
        var title = editor.XLabel;
        List<double> changes = [];
        List<double> previews = [];
        title.Completed = changes.Add;
        title.Preview = previews.Add;
        var window = new Window { Width = width, Height = 100, Content = new InspectorRow("Position", editor) };
        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            Assert.Equal(width < 230 ? 1 : 0, Grid.GetRow(editor));
            Assert.True(x.Bounds.Width > 32 && y.Bounds.Width > 32);
            var start = title.TranslatePoint(new Point(4, 5), window)!.Value;
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start.WithX(start.X + 8));
            Assert.Equal(3.25, previews.Last());
            Assert.Empty(changes);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            window.MouseUp(start, MouseButton.Left);
            Assert.Equal("1.2500", x.Text);
            Assert.Empty(changes);
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start.WithX(start.X + 8));
            window.MouseMove(start.WithX(start.X + 12));
            window.MouseUp(start.WithX(start.X + 12), MouseButton.Left);
            Assert.Equal(4.25, Assert.Single(changes));
            Assert.Equal("27", y.Text);
            x.Text = "invalid";
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start.WithX(start.X + 16));
            window.MouseUp(start, MouseButton.Left);
            Assert.Single(changes);
            Assert.Equal("invalid", x.Text);
        }
        finally
        {
            window.Close();
        }
    }
}
