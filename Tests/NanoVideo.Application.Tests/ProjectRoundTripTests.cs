using NanoVideo.Core.Graph;
using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests;

public sealed class ProjectRoundTripTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("vm-project-");

    [Fact]
    public void CancellingTimelineOpenStopsTheAssetScanBeforeMetadataRefresh()
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Scan"));
        var path = Path.Combine(file.DirectoryPath, file.Document.Timelines.Single().Path);
        var extra = Path.Combine(file.DirectoryPath, "Assets", "extra.txt");
        File.WriteAllText(extra, "text");
        using var cancel = new CancellationTokenSource();
        var reported = new List<int>();
        Assert.Throws<OperationCanceledException>(() => ProjectOpenPlan.Read(path, cancel.Token, (item, total, _) =>
        {
            Assert.True(total > 1);
            reported.Add(item);
            cancel.Cancel();
        }));
        Assert.Equal([1], reported);
        Assert.False(File.Exists(extra + ".meta"));
    }

    [Fact]
    public void DistinguishesUnassignedTemplateInputsFromRemovedBindings()
    {
        var id = Guid.NewGuid();
        var project = ProjectDocument.CreateDefault("测试") with
        {
            Graph = new([new(Guid.NewGuid(), "Midi", "木管", 0, 0)], [])
        };
        Assert.Empty(AssetCatalog.BindingIssues(project));
        Assert.Contains("木管", AssetCatalog.BindingIssues(project, true).Single());
        var broken = project with
        {
            Graph = new([project.Graph.Nodes.Single() with { AssetId = id }], []),
            Sequence = new()
            {
                Tracks = [new(Guid.NewGuid(), "图片", TrackKind.Standard)
                {
                    Clips = [new(Guid.NewGuid(), "夜景", ClipKind.Image, 0, 2) { AssetId = id }]
                }]
            }
        };
        var issues = AssetCatalog.BindingIssues(broken).ToArray();
        Assert.Contains("木管", issues[0]);
        Assert.Contains("夜景", issues[1]);
    }

    [Fact]
    public void ImportSaveAsAndReopenWithoutOriginalDirectory()
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("初稿"));
        var audio = Path.Combine(root.FullName, "总混.wav");
        var midi = Path.Combine(root.FullName, "旋律.mid");
        File.WriteAllText(audio, "audio");
        File.WriteAllText(midi, "midi");
        file = AssetCatalog.Import(AssetCatalog.Import(file, audio), midi);
        Assert.All(file.Document.Assets, media => Assert.StartsWith("Assets/", media.Path));
        var ids = file.Document.Assets.Select(asset => asset.Id).ToArray();
        ProjectStore.Save(file);
        var copy = ProjectCreationService.Create(root.FullName, file.Document with { Name = "副本" }, file);
        Assert.Equal("初稿", ProjectStore.Open(file.Path).Document.Name);
        File.Delete(audio);
        File.Delete(midi);
        Directory.Delete(file.DirectoryPath, true);
        var reopened = ProjectStore.Open(copy.Path);
        Assert.Equal(ids, reopened.Document.Assets.Select(asset => asset.Id));
        Assert.All(reopened.Document.Assets, asset => Assert.True(File.Exists(AssetCatalog.Resolve(reopened, asset))));
    }

    [Fact]
    public void GroupSchemeStaysOnTheGraphAcrossSharedMediaAndTimelines()
    {
        var score = new ProjectAsset(Guid.NewGuid(), AssetKind.Midi, "Assets/events.nvasset");
        var group = new NoteGroupDefinition(Guid.NewGuid(), "A");
        var scheme = new NoteGroupScheme(Guid.NewGuid(), "分轨")
        {
            Groups = [group], Assignments = [new(score.Id, ["one", "two"], [null, group.Id])]
        };
        var node = new VisualNode(Guid.NewGuid(), "NoteGroups", "分组", 0, 0) { GroupScheme = scheme };
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("共用分组") with
        {
            Assets = [score], Graphs = [new(Guid.NewGuid(), "图", new([node], []))]
        });
        var second = TimelineFiles.Create(file.Document, "另一个版本");
        var opened = ProjectStore.Open(ProjectStore.Persist(file with { Document = second }).Path);
        var asset = Assert.Single(opened.Document.Assets);
        var saved = Assert.Single(Assert.Single(opened.Document.Graphs).Graph.Nodes).GroupScheme!;
        Assert.Equal(scheme.Id, saved.Id);
        Assert.Equal(new Guid?[] { group.Id, null }, saved.Resolve(asset.Id, ["two", "one"]));
        Assert.DoesNotContain("Groups", JsonSerializer.Serialize(asset));
    }

    [Fact]
    public void DistinctIdsProtectEqualNamesAndAvoidOverwritingProjects()
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("重名"));
        Assert.Throws<IOException>(() => ProjectCreationService.Create(root.FullName, file.Document));
        var source = Path.Combine(root.FullName, "x.wav");
        File.WriteAllText(source, "a");
        file = AssetCatalog.Import(file, source);
        File.WriteAllText(source, "b");
        file = AssetCatalog.Import(file, source);
        Assert.Equal(["a", "b"], file.Document.Assets.Select(asset => File.ReadAllText(AssetCatalog.Resolve(file, asset))));
        Assert.Throws<ArgumentException>(() => ProjectCreationService.Target(root.FullName, "../test"));
    }

    [Fact]
    public void UnsupportedVersionsAndBrokenWritesPreserveTheLastGoodFile()
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("拒绝覆盖"));
        var initial = File.ReadAllText(file.Path);
        Assert.Throws<ArgumentException>(() => JsonFile.Write(file.Path, double.NaN));
        Assert.Equal(initial, File.ReadAllText(file.Path));
        File.WriteAllText(file.Path, initial.Replace($"\"FormatVersion\": {ProjectDocument.CURRENT_VERSION}", "\"FormatVersion\": 999"));
        Assert.Throws<InvalidDataException>(() => ProjectStore.Open(file.Path));
        Assert.Contains("999", File.ReadAllText(file.Path));
    }

    [Fact]
    public void MissingAudioIsReplacedByAnIndependentCopy()
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("重定位"));
        var old = Path.Combine(root.FullName, "x.wav");
        var replacement = Path.Combine(root.FullName, "y.wav");
        File.WriteAllText(old, "audio");
        file = AssetCatalog.Import(file, old);
        File.Move(old, replacement);
        File.Delete(AssetCatalog.Resolve(file, Assert.Single(file.Document.Assets)));
        var asset = AssetCatalog.Bind(file.DirectoryPath, file.Document.Assets.Single(), replacement);
        File.Delete(replacement);
        Assert.Equal(file.Document.Assets.Single().Id, asset.Id);
        Assert.True(File.Exists(AssetCatalog.Resolve(file, asset)));
    }

    [Fact]
    public void BackupRetentionRecoveryAndHistoryAreIndependentOfOriginal()
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("版本"));
        var first = ProjectStore.Backup(file, 1);
        var next = file with { Document = file.Document with { Name = "新版本" } };
        var second = ProjectStore.Backup(next, 1);
        Assert.False(File.Exists(first));
        Assert.Equal("新版本", ProjectStore.Restore(file, second).Document.Name);
        var settings = new UserSettings().Opened(file).Opened(next);
        Assert.Single(settings.Search("新版本"));
        Assert.Empty(settings.Search("不存在"));
        Assert.Equal("版本", ProjectStore.Open(file.Path).Document.Name);
    }

    public void Dispose()
    {
        root.Delete(true);
    }
}
