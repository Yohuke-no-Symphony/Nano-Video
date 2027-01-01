using Avalonia;
using Avalonia.Headless.XUnit;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class LayerEditingTests
{
    [AvaloniaFact]
    public void TextMatchesItsPreviewBoxAndCanShareATrackWithShapes()
    {
        var model = new PlaybackViewModel();
        var editor = model.Editor;
        var project = ProjectDocument.CreateDefault("图层") with { TimelineId = Guid.NewGuid() };
        editor.Show(project);
        editor.Edited += editor.Show;
        editor.InsertLayer(ClipKind.Text);
        var track = editor.Sequence.Tracks.First();
        var title = Assert.Single(track.Clips);
        var outline = Assert.IsType<PreviewOutline>(PreviewOutline.Resolve(editor, new(960, 540), Matrix.Identity));
        Assert.Equal(title.Box!.Width, outline.Area.Width);
        Assert.Equal(5, outline.Hit(new Point(480, 270)));
        Assert.Equal(-1, outline.Hit(new Point(15, 15)));
        editor.ChangeText(title.Id, "节目标题\n作者名称");
        editor.InsertLayer(ClipKind.Shape, track.Id, title.End);
        var updated = editor.Sequence.Tracks.First();
        Assert.Equal(track.Id, updated.Id);
        Assert.Collection(updated.Clips,
            first => Assert.Equal("节目标题\n作者名称", first.Text!.Content),
            second => Assert.NotNull(second.Shape));
    }
}
