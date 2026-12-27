using System.Text.Json;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Projects;

namespace VisualMusic.Application.Tests;

public sealed class ProjectRoundTripTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("vm-project-");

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
            Scenes = [new(Guid.NewGuid(), "夜景", 0) { ImageId = id }]
        };
        var issues = AssetCatalog.BindingIssues(broken).ToArray();
        Assert.Contains("木管", issues[0]);
        Assert.Contains("夜景", issues[1]);
    }

    [Fact]
    public void CollectSaveAsAndReopenWithoutOriginalDirectory()
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("初稿"));
        var audio = Path.Combine(root.FullName, "总混.wav");
        var midi = Path.Combine(root.FullName, "旋律.mid");
        File.WriteAllText(audio, "audio");
        File.WriteAllText(midi, "midi");
        file = AssetCatalog.Import(AssetCatalog.Import(file, audio), midi);
        Assert.True(file.Document.Assets[0].Linked);
        Assert.False(file.Document.Assets[1].Linked);
        var id = file.Document.MasterId;
        file = AssetCatalog.Collect(file);
        ProjectStore.Save(file);
        var copy = ProjectCreationService.Create(root.FullName, file.Document with { Name = "副本" }, file);
        Assert.Equal("初稿", ProjectStore.Open(file.Path).Document.Name);
        File.Delete(audio);
        File.Delete(midi);
        Directory.Delete(file.DirectoryPath, true);
        var reopened = ProjectStore.Open(copy.Path);
        Assert.Equal(id, reopened.Document.MasterId);
        Assert.All(reopened.Document.Assets, asset => Assert.True(File.Exists(AssetCatalog.Resolve(reopened, asset))));
    }

    [Fact]
    public void DistinctIdsProtectEqualNamesAndAvoidOverwritingProjects()
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("重名"));
        Assert.Throws<IOException>(() => ProjectCreationService.Create(root.FullName, file.Document));
        var source = Path.Combine(root.FullName, "x.wav");
        File.WriteAllText(source, "a");
        file = AssetCatalog.Import(file, source, false);
        File.WriteAllText(source, "b");
        file = AssetCatalog.Import(file, source, false);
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
        File.WriteAllText(file.Path, initial.Replace("\"FormatVersion\": 1", "\"FormatVersion\": 999"));
        Assert.Throws<InvalidDataException>(() => ProjectStore.Open(file.Path));
        Assert.Contains("999", File.ReadAllText(file.Path));
    }

    [Fact]
    public void MissingAudioCanBeRelinkedBeforeCollecting()
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("重定位"));
        var old = Path.Combine(root.FullName, "x.wav");
        var replacement = Path.Combine(root.FullName, "y.wav");
        File.WriteAllText(old, "audio");
        file = AssetCatalog.Import(file, old);
        File.Move(old, replacement);
        Assert.Throws<FileNotFoundException>(() => AssetCatalog.Collect(file));
        var asset = AssetCatalog.Bind(file.DirectoryPath, file.Document.Assets.Single(), replacement, true);
        Assert.Equal(file.Document.MasterId, asset.Id);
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
