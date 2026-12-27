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
        var initial = template.Document;
        var project = initial with
        {
            Name = "新工程",
            Graph = new([new(Guid.NewGuid(), "Audio", "输入", 0, 0) { AssetId = initial.MasterId }], [])
        };
        var copy = ProjectCreationService.Create(root.FullName, project, template, selected, link);
        var saved = ProjectStore.Open(copy.Path);
        var savedMaster = saved.Document.Assets[0];
        Assert.Equal(2, saved.Document.Assets.Length);
        Assert.Equal(initial.MasterId, saved.Document.MasterId);
        Assert.Equal(savedMaster.Id, saved.Document.Graph!.Nodes[0].AssetId);
        Assert.Equal(link, savedMaster.Linked);
        Assert.Equal("selected", File.ReadAllText(AssetCatalog.Resolve(saved, savedMaster)));
        Assert.Equal("analysis", File.ReadAllText(AssetCatalog.Resolve(saved, saved.Document.Assets[1])));
        Assert.Equal("original", File.ReadAllText(AssetCatalog.Resolve(template, template.Document.Assets[0])));
        Assert.Empty(AssetCatalog.BindingIssues(saved.Document));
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
