using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class TimelineKeySelectionTests
{
    [AvaloniaFact]
    public void DraggingTwoChannelsUsesOnePreviewSnapshotAndOneUndoWhileCancelAndCollisionsDoNothing()
    {
        var key = new Keyframe(2, new Vector2(20, 40))
        {
            InTangent = .5, OutTangent = .7, InTangentY = -.2, OutTangentY = -.9,
            Interpolation = InterpolationKind.Cubic, InterpolationY = InterpolationKind.Smooth
        };
        var clip = new Clip(Guid.NewGuid(), "Title", ClipKind.Shape, 1, 12)
        {
            Curves =
            [
                new("Position", [key, key with { Time = 9 }]),
                new("Scale", [new(3, new Vector2(1, 1.25))])
            ]
        };
        var track = new Track(Guid.NewGuid(), "Picture", TrackKind.Standard) { Clips = [clip] };
        var document = ProjectDocument.CreateDefault("Selection") with { Sequence = new() { Tracks = [track] } };
        var model = new PlaybackViewModel();
        model.Configure(document, 16);
        model.SetPosition(6);
        model.SeekRequested += _ => Assert.Fail("选键和拖键不能移动播放头。");
        var editor = model.Editor;
        var history = new ProjectHistory();
        var previews = new List<ProjectDocument>();
        editor.PreviewRequested += previews.Add;
        editor.Edited += changed =>
        {
            history.Record(editor.Document);
            editor.Show(changed);
        };
        editor.Show(document);
        editor.ToggleExpanded(track.Id);
        editor.ToggleExpanded(clip.Id);
        var board = new TimelineBoard(editor) { Offset = 29 };
        var window = new Window { Width = 1030, Height = 310, Content = board };
        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            Point At(string channel, double time, double y = 27)
            {
                var row = editor.Rows.Single(item => item.Property == channel);
                return new(TimelineBoard.HEADER + editor.Range.Pixel(time, board.Bounds.Width - TimelineBoard.HEADER),
                    row.Top - board.Offset + y);
            }
            void Drag(Point from, Point to)
            {
                window.MouseMove(from);
                window.MouseDown(from, MouseButton.Left);
                window.MouseMove(to);
                window.MouseUp(to, MouseButton.Left);
            }
            Clip Layer(ProjectDocument project) => project.Sequence.Tracks[0].Clips[0];
            Keyframe First(ProjectDocument project, string name) => Layer(project).Curves.Single(c => c.Property == name).Keys[0];
            Drag(At("Scale", 5, 48), At("Position", 2, 3));
            Assert.Empty(editor.SelectedClips);
            Assert.Equal(2, editor.SelectedKeys.Count);
            Assert.Empty(previews);
            var source = At("Position", 3);
            var target = At("Position", 4);
            window.MouseDown(source, MouseButton.Left);
            window.MouseMove(At("Position", 3.5));
            window.MouseMove(target);
            Assert.Same(document, editor.Document);
            Assert.Equal(3, First(previews[^1], "Position").Time, 8);
            Assert.Equal(4, First(previews[^1], "Scale").Time, 8);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            window.MouseUp(target, MouseButton.Left);
            Assert.Same(document, previews[^1]);
            Assert.Null(editor.FieldPreview);
            Assert.Empty(history.Snapshots);
            Drag(source, At("Position", 10));
            Assert.Same(document, editor.Document);
            Assert.Equal(2, editor.SelectedKeys.Count);
            Assert.Empty(history.Snapshots);
            Drag(source, target);
            Assert.Single(history.Snapshots);
            Assert.Equal(2, editor.SelectedKeys.Count);
            var moved = First(editor.Document, "Position");
            Assert.Equal(key, moved with { Time = key.Time });
            Assert.Equal(3, moved.Time, 8);
            Assert.Equal(4, First(editor.Document, "Scale").Time, 8);
            Assert.Equal(clip.Start, Layer(editor.Document).Start);
            Assert.Equal(clip.Duration, Layer(editor.Document).Duration);
            editor.Show(history.Undo(editor.Document));
            Assert.Same(document.Sequence, editor.Sequence);
            Assert.Empty(editor.SelectedKeys);
            Drag(At("Position", 2, 3), At("Scale", 5, 48));
            window.KeyPress(Key.C, RawInputModifiers.Control, PhysicalKey.C, null);
            window.KeyPress(Key.V, RawInputModifiers.Control, PhysicalKey.V, null);
            Assert.Equal(2, editor.SelectedKeys.Count);
            Assert.Equal([5d, 6d], editor.SelectedKeys.Select(item => item.KeyTime!.Value).Order());
            Assert.Equal(3, Layer(editor.Document).Curves[0].Keys.Length);
            window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
            Assert.Empty(editor.SelectedKeys);
            Assert.Empty(editor.SelectedClips);
            Assert.Equal(clip.Curves[0].Keys, Layer(editor.Document).Curves[0].Keys);
            Assert.Equal(clip.Curves[1].Keys, Layer(editor.Document).Curves[1].Keys);
            window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
            Assert.Equal(clip.Id, Layer(editor.Document).Id);
            Assert.Equal(6, model.Position);
        }
        finally
        {
            window.Close();
        }
    }
}
