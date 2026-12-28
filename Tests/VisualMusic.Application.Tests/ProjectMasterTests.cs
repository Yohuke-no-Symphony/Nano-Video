using VisualMusic.Application.Projects;
using VisualMusic.Core.Projects;

namespace VisualMusic.Application.Tests;

public sealed class ProjectMasterTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("vm-master-");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NewMasterReusesTemplateBindingsAndKeepsAnalysisTracks(bool link)
    {
        var master = Path.Combine(root.FullName, "原主轨.wav");
        var analysis = Path.Combine(root.FullName, "分轨.wav");
        var selected = Path.Combine(root.FullName, "新主轨.wav");
        File.WriteAllText(master, "original");
        File.WriteAllText(analysis, "analysis");
        File.WriteAllText(selected, "selected");
        var template = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("工程模板"));
        template = AssetCatalog.Import(AssetCatalog.Import(template, master, false), analysis, false);
        var initial = template.Document with { MasterId = template.Document.Assets[0].Id };
        var project = initial with
        {
            Name = "新工程",
            Graphs = [new(Guid.NewGuid(), "音频", new([new(Guid.NewGuid(), "Audio", "输入", 0, 0) { AssetId = initial.MasterId }], []))]
        };
        var copy = ProjectCreationService.Create(root.FullName, project, template, selected, link);
        var saved = ProjectStore.Open(copy.Path);
        var savedMaster = saved.Document.Assets[0];
        Assert.Equal(2, saved.Document.Assets.Length);
        Assert.Equal(initial.MasterId, saved.Document.MasterId);
        Assert.Equal(savedMaster.Id, saved.Document.Graphs.Single().Graph.Nodes[0].AssetId);
        Assert.Equal(link, savedMaster.Linked);
        Assert.Equal("selected", File.ReadAllText(AssetCatalog.Resolve(saved, savedMaster)));
        Assert.Equal("analysis", File.ReadAllText(AssetCatalog.Resolve(saved, saved.Document.Assets[1])));
        Assert.Equal("original", File.ReadAllText(AssetCatalog.Resolve(template, template.Document.Assets[0])));
        Assert.Empty(AssetCatalog.BindingIssues(saved.Document));
    }

    [Fact]
    public void ExplicitMasterDurationPlacesOnlyOneAudioClipAndKeepsMarkers()
    {
        var audio = Path.Combine(root.FullName, "指定.wav");
        File.WriteAllText(audio, "source");
        var marker = new TimelineMarker(Guid.NewGuid(), "间奏", 2, MarkerKind.Chapter);
        var project = ProjectDocument.CreateDefault("分轨") with { Sequence = new() { Markers = [marker] } };
        var file = ProjectCreationService.Create(root.FullName, project, masterAudio: audio, masterDuration: 5);
        var document = ProjectStore.Open(file.Path).Document;
        Assert.Equal(marker, Assert.Single(document.Sequence.Markers));
        var track = Assert.Single(document.Sequence.Tracks);
        Assert.Equal(TrackKind.Audio, track.Kind);
        var clip = Assert.Single(track.Clips);
        Assert.Equal(5, clip.Duration);
        Assert.Equal(document.MasterId, clip.AssetId);
        var copied = ProjectCreationService.Create(root.FullName, document with { Name = "更新" }, file,
            masterAudio: audio, masterDuration: 6);
        Assert.Single(copied.Document.Sequence.Tracks);
        Assert.Equal(clip.Id, copied.Document.Sequence.Tracks.Single().Clips.Single().Id);
    }

    [Fact]
    public void InvalidAudioLeavesNeitherAProjectNorStagingFolder()
    {
        var project = ProjectDocument.CreateDefault("未创建");
        var invalid = Path.Combine(root.FullName, "错误.mid");
        File.WriteAllText(invalid, "test");
        Assert.Throws<InvalidDataException>(() =>
            ProjectCreationService.Create(root.FullName, project, masterAudio: invalid));
        Assert.Throws<FileNotFoundException>(() =>
            ProjectCreationService.Create(root.FullName, project, masterAudio: invalid + ".wav"));
        Assert.Empty(root.GetDirectories());
        Assert.True(File.Exists(invalid));
    }

    public void Dispose() => root.Delete(true);
}
