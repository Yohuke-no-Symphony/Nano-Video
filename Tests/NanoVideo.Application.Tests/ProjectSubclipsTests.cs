using System.Text.Json.Nodes;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests;

public sealed class ProjectSubclipsTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nanovideo-subclips-");

    [Fact]
    public void ManifestSnapshotsAndCompositionCopiesKeepOneProjectLevelCollection()
    {
        var project = Create("选段", "远山.mp4", out var video);
        var item = new NamedSubclip(Guid.NewGuid(), "日落", new(video.Id, 6006d / 30000, 12012d / 30000,
            SourceStreams.VideoOnly));
        var original = project.Document;
        var marked = ProjectSubclips.Add(original, item);
        Assert.Empty(original.Subclips);
        var variant = TimelineFiles.Create(marked, "竖屏", marked.TimelineId);
        Assert.Equal(item, Assert.Single(variant.Subclips));
        var saved = ProjectStore.Persist(project with { Document = variant });
        var manifest = JsonNode.Parse(File.ReadAllText(saved.Path))!.AsObject();
        Assert.Equal(1, manifest["FormatVersion"]!.GetValue<int>());
        Assert.Equal("VideoOnly", manifest["Subclips"]![0]!["Selection"]!["Streams"]!.GetValue<string>());
        Assert.DoesNotContain("Duration", manifest["Subclips"]!.ToJsonString());
        foreach (var composition in saved.Document.Timelines)
        {
            var path = Path.Combine(saved.DirectoryPath, composition.Path);
            Assert.DoesNotContain("Subclips", File.ReadAllText(path));
            Assert.Equal(item, Assert.Single(ProjectStore.Open(path).Document.Subclips));
        }
        var renamed = ProjectSubclips.Rename(saved.Document, item.Id, "  山顶  ");
        var copyId = Guid.NewGuid();
        var duplicated = ProjectSubclips.Duplicate(renamed, item.Id, copyId, "山顶 副本");
        Assert.Equal(item with { Name = "山顶" }, duplicated.Subclips[0]);
        Assert.Equal(item with { Name = "山顶 副本", Id = copyId }, duplicated.Subclips[1]);
        Assert.Same(duplicated, ProjectSubclips.Rename(duplicated, copyId, "山顶 副本"));
        var snapshot = ProjectStore.Backup(saved with { Document = duplicated }, 2);
        var restored = ProjectStore.Restore(saved, snapshot);
        Assert.Equal(duplicated.Subclips, restored.Document.Subclips);
        Assert.Equal(item, Assert.Single(ProjectStore.Open(saved.Path).Document.Subclips));
        var removed = ProjectSubclips.Remove(restored.Document, item.Id);
        Assert.Equal(copyId, Assert.Single(removed.Subclips).Id);
        Assert.Single(removed.Assets);
        Assert.Same(restored.Document.Sequence, removed.Sequence);

        manifest.Remove("Subclips");
        File.WriteAllText(saved.Path, manifest.ToJsonString());
        Assert.Empty(ProjectStore.Open(saved.Path).Document.Subclips);
    }

    [Fact]
    public void NamedRangeAloneProtectsItsMediaWithoutRequiringPlaybackOrAnExtraFile()
    {
        var file = Create("参考声音", "对白.wav", out var audio);
        var item = new NamedSubclip(Guid.NewGuid(), "倒吸气", new(audio.Id, 1733d / 48000, 2620d / 48000,
            SourceStreams.AudioOnly));
        var marked = ProjectSubclips.Add(file.Document, item);
        Assert.True(ProjectReferences.UsesAsset(marked, audio.Id));
        Assert.Empty(ProjectReferences.PlaybackMedia(marked, _ => []));
        Assert.Empty(marked.Sequence.Tracks);
        var renamed = AssetFolders.RenameAsset(marked, audio.Id, "旁白.wav");
        var collected = AssetCatalog.Collect(file with { Document = renamed });
        var loaded = ProjectStore.Open(ProjectStore.Persist(collected).Path);
        Assert.Equal(item, Assert.Single(loaded.Document.Subclips));
        Assert.False(Assert.Single(loaded.Document.Assets).Linked);
        Assert.Single(Directory.GetFiles(loaded.DirectoryPath, "*.wav", SearchOption.AllDirectories));
        var unmarked = ProjectSubclips.Remove(loaded.Document, item.Id);
        Assert.False(ProjectReferences.UsesAsset(unmarked, audio.Id));
        Assert.Equal(loaded.Document.Assets, unmarked.Assets);
    }

    [Fact]
    public void InvalidIdsRangesAndStreamsAreRejectedBeforeAnyProjectWrite()
    {
        var file = Create("校验", "配音.wav", out var audio);
        var item = new NamedSubclip(Guid.NewGuid(), "开场", new(audio.Id, 1, 2));
        var saved = File.ReadAllText(file.Path);
        NamedSubclip[][] cases =
        [
            [item, item], [item with { Id = audio.Id }], [item with { Id = Guid.Empty }],
            [item with { Name = " " }], [item with { Selection = null! }], [null!],
            [item with { Selection = new(Guid.NewGuid(), 1, 2) }],
            [item with { Selection = new(audio.Id, -1, 2) }],
            [item with { Selection = new(audio.Id, 3, 3) }],
            [item with { Selection = new(audio.Id, 3, double.PositiveInfinity) }],
            [item with { Selection = new(audio.Id, 1, 2, SourceStreams.VideoOnly) }],
            [item with { Selection = new(audio.Id, 1, 2, (SourceStreams)200) }]
        ];
        foreach (var invalid in cases)
        {
            var next = file with { Document = file.Document with { Subclips = invalid } };
            Assert.Throws<InvalidDataException>(() => ProjectStore.Persist(next));
            Assert.Throws<InvalidDataException>(() => ProjectStore.Backup(next, 1));
        }
        Assert.Equal(saved, File.ReadAllText(file.Path));
        var valid = ProjectSubclips.Add(file.Document, item);
        Assert.Throws<InvalidDataException>(() => ProjectSubclips.Add(valid, item));
        Assert.Throws<InvalidDataException>(() => ProjectSubclips.Rename(valid, item.Id, " "));
        Assert.Throws<InvalidDataException>(() => ProjectSubclips.Remove(valid, Guid.NewGuid()));
        Assert.Throws<InvalidDataException>(() => ProjectStore.Save(file with { Document = valid with { Assets = [] } }));
        Assert.Equal(saved, File.ReadAllText(file.Path));
        ProjectStore.Save(file with { Document = valid });
        var corrupt = JsonNode.Parse(File.ReadAllText(file.Path))!;
        corrupt["Subclips"]![0]!["Selection"]!["AssetId"] = Guid.NewGuid();
        File.WriteAllText(file.Path, corrupt.ToJsonString());
        Assert.Throws<InvalidDataException>(() => ProjectStore.Open(file.Path));
    }

    [Fact]
    public void FullTemplatesKeepAllRangesAndVisualOrNodeImportsRemapOnlyTheirOwnAssets()
    {
        var file = Create("原工程", "远山.mp4", out var video);
        file = Import(file, "配音.wav", out var audio);
        var picture = new NamedSubclip(Guid.NewGuid(), "入夜", new(video.Id, 6, 12, SourceStreams.VideoOnly));
        var voice = new NamedSubclip(Guid.NewGuid(), "呼吸", new(audio.Id, 1, 3, SourceStreams.AudioOnly));
        var track = new Track(Guid.NewGuid(), "主画面", TrackKind.Standard)
        {
            Clips = [new(Guid.NewGuid(), video.Name, ClipKind.Video, 0, 6)
            {
                AssetId = video.Id, SourceIn = 6, SourceDuration = 20
            }]
        };
        file = file with { Document = file.Document with { Sequence = new() { Tracks = [track] }, Subclips = [picture, voice] } };
        var catalog = new LibraryCatalog(root.FullName, Path.Combine(root.FullName, "app"));
        var template = catalog.SaveTemplate("暮色", file);
        var independent = catalog.CreateProject(template, root.FullName, "模板项目");
        Assert.Equal(file.Document.Subclips, ProjectStore.Open(independent.Path).Document.Subclips);
        var target = Create("目标", "已有.png", out var image);
        var existing = new NamedSubclip(Guid.NewGuid(), "已有", new(image.Id, 0, 4));
        target = target with { Document = ProjectSubclips.Add(target.Document, existing) };
        var visuals = catalog.OpenTimelineTemplate(template);
        var once = visuals.CreateTimeline(target);
        var twice = visuals.CreateTimeline(once);
        Assert.Equal(3, twice.Document.Subclips.Length);
        Assert.Equal(existing, twice.Document.Subclips[0]);
        Assert.DoesNotContain(twice.Document.Assets, a => a.Kind == AssetKind.Audio);
        foreach (var imported in new[] { once, twice })
        {
            var mapped = imported.Document.Subclips[^1];
            var assetId = imported.Document.Sequence.Tracks.Single().Clips.Single().AssetId!.Value;
            Assert.NotEqual(video.Id, assetId);
            Assert.NotEqual(picture.Id, mapped.Id);
            Assert.Equal(picture.Selection with { AssetId = assetId }, mapped.Selection);
        }
        Assert.NotEqual(once.Document.Subclips[^1].Id, twice.Document.Subclips[^1].Id);
        var input = new VisualNode(Guid.NewGuid(), "Audio", "对白", 0, 0) { AssetId = audio.Id };
        var group = catalog.SaveGroup("配音输入", file, new([input], []), new HashSet<Guid> { input.Id });
        var withGroup = catalog.InsertGroup(group, twice, new([], []));
        Assert.Equal(4, withGroup.Subclips.Length);
        var mediaId = Assert.Single(withGroup.Graph!.Nodes).AssetId!.Value;
        Assert.NotEqual(audio.Id, mediaId);
        Assert.NotEqual(voice.Id, withGroup.Subclips[^1].Id);
        Assert.Equal(voice.Selection with { AssetId = mediaId }, withGroup.Subclips[^1].Selection);
        var persisted = ProjectStore.Persist(twice with { Document = withGroup });
        Assert.Equal(withGroup.Subclips, ProjectStore.Open(persisted.Path).Document.Subclips);
    }

    private ProjectFile Create(string name, string path, out ProjectAsset asset) =>
        Import(ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault(name)), path, out asset);

    private ProjectFile Import(ProjectFile file, string path, out ProjectAsset asset)
    {
        var original = Path.Combine(root.FullName, path);
        File.WriteAllBytes(original, [1, 2, 3]);
        return AssetCatalog.Import(file, original, out asset, true, null, default);
    }

    public void Dispose() => root.Delete(true);
}
