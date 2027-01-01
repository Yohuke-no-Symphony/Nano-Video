using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class TimelineCursorTests
{
    [AvaloniaFact]
    public void ExpandedChannelsShowTheFinalPointerPositionAndSkipOffscreenCursorRecords()
    {
        var clip = new Clip(Guid.NewGuid(), "标题", ClipKind.Text, 0, 10) { Text = new("标题") };
        var track = new Track(Guid.NewGuid(), "图层", TrackKind.Standard) { Clips = [clip] };
        var project = ProjectDocument.CreateDefault("拖动") with { Sequence = new() { Tracks = [track] } };
        var model = new PlaybackViewModel();
        model.Configure(project, 10);
        model.SeekRequested += model.SetPosition;
        model.Editor.Show(project);
        model.Editor.ToggleExpanded(track.Id);
        model.Editor.ToggleExpanded(clip.Id);
        var panel = new TimelinePanel(model);
        var window = new Window { Width = 960, Height = 420, Content = panel };
        try
        {
            window.Show();
            using var initial = window.CaptureRenderedFrame();
            var ruler = panel.GetVisualDescendants().OfType<TimelineRuler>().Single();
            var cursor = panel.GetVisualDescendants().OfType<TimelineCursor>().Single();
            Assert.True(panel.GetVisualDescendants().OfType<TimelineBoard>().Single().HasVisibleChannels);
            var recorded = new List<double>();
            cursor.Recorded += _ => recorded.Add(model.Position.TotalSeconds);
            var releases = 0;
            model.ScrubFinished += () => releases++;
            Point At(double time) => ruler.TranslatePoint(new(model.Range.Pixel(time, ruler.Bounds.Width), 8), window)!.Value;
            window.MouseDown(At(2), MouseButton.Left);
            window.MouseMove(At(9));
            window.MouseMove(At(1));
            window.MouseMove(At(7));
            window.MouseUp(At(7), MouseButton.Left);
            using var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            Assert.Equal(1, releases);
            Assert.Equal(7, recorded[^1], 6);
            using var stream = new MemoryStream();
            frame.Save(stream, PngBitmapEncoderOptions.Default);
            stream.Position = 0;
            using var pixels = SKBitmap.Decode(stream);
            var marker = cursor.TranslatePoint(new(model.Range.Pixel(7, cursor.Bounds.Width), 3), window)!.Value;
            var color = Assert.IsAssignableFrom<ISolidColorBrush>(TimelinePaint.Playhead.Brush).Color;
            Assert.Equal(new SKColor(color.R, color.G, color.B, color.A), pixels.GetPixel((int)marker.X, (int)marker.Y));

            recorded.Clear();
            model.Range = new(10, 0, 3);
            using var outside = window.CaptureRenderedFrame();
            Assert.Empty(recorded);
        }
        finally
        {
            window.Close();
        }
    }
}
