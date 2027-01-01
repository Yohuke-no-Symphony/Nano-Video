using NanoVideo.Core.Projects;
using NanoVideo.Media.Tests;

namespace NanoVideo.Export.Tests;

public sealed class ChapterTests
{
    [Fact]
    public async Task SnapshotsChaptersAndEscapesMetadataDelimiters()
    {
        using var fixture = new AudioFixture(1);
        var video = Path.Combine(fixture.DirectoryPath, "章节.mp4");
        const string TITLE = "I  起始 # ; = \\ 章节";
        const string NEXT = "II 夜色\n[CHAPTER]\ntitle=另一行";
        var chapters = new List<VideoChapter> { new(0, TITLE), new(0.347, NEXT) };
        await ExportTools.EncodeAsync(fixture.Path, video, 1, new(Chapters: chapters), onFrame: _ => chapters.Clear());
        using var probe = await ExportTools.ProbeAsync(video);
        var markers = probe.RootElement.GetProperty("chapters");
        Assert.Equal(2, markers.GetArrayLength());
        Assert.Equal(TITLE, markers[0].GetProperty("tags").GetProperty("title").GetString());
        Assert.Equal(NEXT, markers[1].GetProperty("tags").GetProperty("title").GetString());
        Assert.Equal("0.347000", markers[0].GetProperty("end_time").GetString());
        Assert.Equal("0.347000", markers[1].GetProperty("start_time").GetString());
        Assert.Equal("1.000000", markers[1].GetProperty("end_time").GetString());
        Assert.Empty(Directory.GetFiles(fixture.DirectoryPath, "*.ffmetadata"));
    }

    [Fact]
    public void ClippingDoesNotMergeAuthoredChaptersInTheSameMillisecond()
    {
        var chapters = ChapterMetadata.ForRange(
        [
            new(Guid.NewGuid(), "后", .2502, MarkerKind.Chapter),
            new(Guid.NewGuid(), "前章", .1, MarkerKind.Chapter),
            new(Guid.NewGuid(), "先", .2501, MarkerKind.Chapter)
        ], .25, .5);
        Assert.Equal(["先", "后"], chapters.Select(chapter => chapter.Title));
        Assert.Throws<InvalidDataException>(() => ChapterMetadata.Build(chapters, .5));
    }

    [Fact]
    public async Task RejectsMarkersSharingTheSameMillisecond()
    {
        using var fixture = new AudioFixture(1);
        var video = Path.Combine(fixture.DirectoryPath, "章节.mp4");
        var options = new VideoExportOptions(Chapters: [new(0.1, "一"), new(0.1001, "二")]);
        await Assert.ThrowsAsync<InvalidDataException>(() => ExportTools.EncodeAsync(fixture.Path, video, 1, options));
        Assert.False(File.Exists(video));
    }

    [Fact]
    public async Task RequiresOverwritePermissionAndProtectsAnOutputThatChangedDuringRendering()
    {
        using var fixture = new AudioFixture(1);
        var video = Path.Combine(fixture.DirectoryPath, "已有.mp4");
        await File.WriteAllTextAsync(video, "previous");
        await Assert.ThrowsAsync<IOException>(() => ExportTools.EncodeAsync(fixture.Path, video, 1));
        Assert.Equal("previous", await File.ReadAllTextAsync(video));
        var settings = new VideoExportOptions(Overwrite: true, Chapters: [new(0, "一")]);
        await Assert.ThrowsAsync<IOException>(() => ExportTools.EncodeAsync(fixture.Path, video, 1, settings, onFrame: i =>
        {
            if (i == 2)
            {
                File.WriteAllText(video, "changed during export");
            }
        }));
        Assert.Equal("changed during export", await File.ReadAllTextAsync(video));
        Assert.Empty(Directory.GetFiles(fixture.DirectoryPath, ".nanovideo-*"));
    }
}
