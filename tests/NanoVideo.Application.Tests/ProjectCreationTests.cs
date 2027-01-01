using System.Text.Json.Nodes;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests;

public sealed class ProjectCreationTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-creation-");

    [Fact]
    public void TemplateCopyPreservesClipsAndSeparateAnalysisSources()
    {
        var sound = Path.Combine(root.FullName, "原声.wav");
        var analysis = Path.Combine(root.FullName, "分轨.wav");
        File.WriteAllText(sound, "original");
        File.WriteAllText(analysis, "analysis");
        var template = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("工程模板"));
        template = AssetCatalog.Import(AssetCatalog.Import(template, sound), analysis);
        var assets = template.Document.Assets;
        var clip = new Clip(Guid.NewGuid(), "原声", ClipKind.Audio, 1, 5) { AssetId = assets[0].Id };
        var marker = new TimelineMarker(Guid.NewGuid(), "间奏", 2, MarkerKind.Chapter);
        var project = template.Document with
        {
            Name = "新工程",
            Sequence = new()
            {
                Tracks = [new(Guid.NewGuid(), "声音", TrackKind.Standard) { Clips = [clip] }],
                Markers = [marker]
            },
            Graphs = [new(Guid.NewGuid(), "音频", new([new(Guid.NewGuid(), "Audio", "输入", 0, 0) { AssetId = assets[1].Id }], []))]
        };
        var saved = ProjectStore.Open(ProjectCreationService.Create(root.FullName, project, template).Path);
        Assert.Equal(2, saved.Document.Assets.Length);
        Assert.Equal(assets[1].Id, saved.Document.Graphs.Single().Graph.Nodes[0].AssetId);
        var copied = Assert.Single(Assert.Single(saved.Document.Sequence.Tracks).Clips);
        Assert.Equal((clip.Id, clip.AssetId, clip.Start, clip.Duration), (copied.Id, copied.AssetId, copied.Start, copied.Duration));
        Assert.Equal(marker, Assert.Single(saved.Document.Sequence.Markers));
        Assert.Equal("original", File.ReadAllText(AssetCatalog.Resolve(saved, saved.Document.Assets[0])));
        Assert.Equal("analysis", File.ReadAllText(AssetCatalog.Resolve(saved, saved.Document.Assets[1])));
        Assert.Empty(AssetCatalog.BindingIssues(saved.Document));
    }

    [Fact]
    public void LegacyTimelineAndBackupIgnoreObsoleteAudioReferencesUntilNormalSave()
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("旧工程"));
        var sound = Path.Combine(root.FullName, "unused.wav");
        File.WriteAllText(sound, "original");
        file = AssetCatalog.Import(file, sound, out var asset, null, default);
        file = ProjectStore.Persist(file);
        var path = Path.Combine(file.DirectoryPath, Assert.Single(file.Document.Timelines).Path);
        var legacy = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        legacy["MasterId"] = asset.Id;
        var original = legacy.ToJsonString();
        File.WriteAllText(path, original);
        var opened = ProjectStore.Open(path);
        Assert.Equal(original, File.ReadAllText(path));
        Assert.Empty(AssetDatabase.Open(opened).GetUsages(asset.Id));
        Assert.False(ProjectReferences.UsesAsset(opened.Document, asset.Id));
        Assert.Empty(opened.Document.Sequence.Tracks);
        var snapshot = ProjectStore.Backup(opened, 1);
        var data = JsonNode.Parse(File.ReadAllText(snapshot))!.AsObject();
        data["MasterId"] = Guid.NewGuid();
        data["Timelines"]![0]!["MasterId"] = Guid.NewGuid();
        File.WriteAllText(snapshot, data.ToJsonString());
        var restored = ProjectStore.Restore(opened, snapshot);
        var saved = ProjectStore.Persist(restored);
        Assert.False(JsonNode.Parse(File.ReadAllText(path))!.AsObject().ContainsKey("MasterId"));
        Assert.Equal(asset.Id, Assert.Single(ProjectStore.Open(saved.Path).Document.Assets).Id);
        Assert.Equal("original", File.ReadAllText(AssetCatalog.Resolve(saved, asset)));
    }

    [Fact]
    public void MissingTemplateAudioLeavesNeitherAProjectNorStagingFolder()
    {
        var template = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("原件"));
        var project = template.Document with
        {
            Name = "未创建", Assets = [new(Guid.NewGuid(), AssetKind.Audio, "Assets/缺失.wav")]
        };
        Assert.Throws<FileNotFoundException>(() => ProjectCreationService.Create(root.FullName, project, template));
        Assert.Equal(template.DirectoryPath, Assert.Single(root.GetDirectories()).FullName);
        Assert.True(File.Exists(template.Path));
    }

    public void Dispose() => root.Delete(true);
}
