using VisualMusic.Application.Library;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Graph;
using VisualMusic.Core.Projects;
using static VisualMusic.Application.Projects.AssetFolders;

namespace VisualMusic.Application.Tests;

public sealed class AssetFolderTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("vm-folders-");

    [Fact]
    public void LegacyProjectsDeriveRootsAndScriptsFromTheCurrentGraph()
    {
        var path = Path.Combine(root.FullName, "旧版.vmusic");
        File.WriteAllText(path, """
            {"FormatVersion":1,"Name":"旧版","Width":320,"Height":180,"FrameRate":{"Numerator":24}}
            """);
        var document = ProjectStore.Open(path).Document;
        Assert.Equal(["视觉", "脚本", "音频", "图", "时间轴"], All(document).Select(folder => folder.Name));
        Assert.All(All(document), folder =>
        {
            Assert.True(folder.IsRoot);
            Assert.Throws<InvalidDataException>(() => Rename(document, folder.Id, "其他"));
            Assert.Throws<InvalidDataException>(() => Move(document, folder.Id, AudioRoot));
            Assert.Throws<InvalidDataException>(() => Delete(document, folder.Id));
        });
        foreach (var kind in Enum.GetValues<AssetKind>())
        {
            var asset = new ProjectAsset(Guid.NewGuid(), kind, "未定位", true);
            Assert.Equal(kind == AssetKind.Image ? VisualRoot : AudioRoot, FolderOf(document, asset));
        }
        document = document with
        {
            Graph = new([Node("Code"), Node("Draw"), Node("Shader"), Node("Image"), Node("Code") with { Source = " " }], [])
        };
        Assert.Equal(["Code", "Draw", "Shader"], Scripts(document).Select(n => n.Kind));
        Assert.All(Scripts(document), node => Assert.Equal(ScriptRoot, FolderOf(document, node)));
    }

    [Fact]
    public void RejectsCyclesCrossCategoryMovesAndSiblingConflictsWithoutChangingTheOriginal()
    {
        var document = ProjectDocument.CreateDefault("目录");
        var parent = Add(ref document, VisualRoot, "背景");
        var child = Add(ref document, parent, "远景");
        var other = Add(ref document, VisualRoot, "Sky");
        var clash = Add(ref document, VisualRoot, "远景");
        var snapshot = document;
        Assert.Throws<InvalidDataException>(() => Create(document, parent, " ../ "));
        Assert.Throws<InvalidDataException>(() => Create(document, VisualRoot, " sky "));
        Assert.Throws<InvalidDataException>(() => Rename(document, parent, "SKY"));
        Assert.Throws<InvalidDataException>(() => Move(document, parent, child));
        Assert.Throws<InvalidDataException>(() => Move(document, parent, parent));
        Assert.Throws<InvalidDataException>(() => Move(document, child, AudioRoot));
        Assert.Throws<InvalidDataException>(() => Move(document, child, VisualRoot));
        Assert.Throws<InvalidDataException>(() => Delete(document, parent));
        document = Move(Rename(document, clash, "近景"), child, other);
        Assert.Equal(other, document.Folders.Single(f => f.Id == child).ParentId);
        Assert.Equal(parent, snapshot.Folders.Single(f => f.Id == child).ParentId);
        Assert.Equal("远景", snapshot.Folders.Single(f => f.Id == clash).Name);
    }

    [Fact]
    public void DeletingAFolderPromotesItsContentsAndOnlyDeletingAssetsPrunesAssignments()
    {
        var script = Node("Code");
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Audio, "未定位.wav", true);
        var document = ProjectDocument.CreateDefault("清理") with { Graph = new([script], []), Assets = [asset] };
        var parent = Add(ref document, ScriptRoot, "开场");
        var branch = Add(ref document, parent, "闪光");
        var leaf = Add(ref document, branch, "高亮");
        var audio = Add(ref document, AudioRoot, "分轨");
        Assert.Throws<InvalidDataException>(() => MoveAsset(document, asset.Id, branch));
        Assert.Throws<InvalidDataException>(() => MoveScript(document, script.Id, audio));
        document = MoveScript(MoveAsset(document, asset.Id, audio), script.Id, branch);
        Assert.Same(document, Prune(document));
        var promoted = Delete(document, branch);
        Assert.Equal(parent, FolderOf(promoted, script));
        Assert.Equal(parent, promoted.Folders.Single(f => f.Id == leaf).ParentId);
        Assert.Empty(Delete(promoted, parent).ScriptFolderIds);
        Assert.Empty(Delete(promoted, audio).AssetFolderIds);

        var removed = document with { Assets = [], Graph = new([], []) };
        var cleaned = Prune(removed);
        Assert.Equal(branch, cleaned.ScriptFolderIds[script.Id]);
        Assert.Empty(cleaned.AssetFolderIds);
        Assert.Equal(document.Folders, cleaned.Folders);
        var cleared = ScriptAssets.Delete(cleaned, script.Id);
        Assert.Empty(cleared.ScriptFolderIds);
        var file = new ProjectFile(Path.Combine(root.FullName, "清理.vmusic"), cleared with { Graph = null });
        ProjectStore.Save(file);
        var persisted = JsonFile.Read<ProjectDocument>(file.Path);
        Assert.Empty(persisted.ScriptFolderIds);
        Assert.Empty(persisted.AssetFolderIds);
    }

    [Fact]
    public void DeepDirectoriesRoundTripAsAFlatTableAndCorruptParentsAreRejected()
    {
        var parent = AudioRoot;
        var folders = new List<AssetFolder>();
        for (var index = 0; index < 128; index++)
        {
            var folder = new AssetFolder(Guid.NewGuid(), parent, "分轨");
            folders.Add(folder);
            parent = folder.Id;
        }
        var file = ProjectCreationService.Create(root.FullName,
            ProjectDocument.CreateDefault("层级") with { Folders = folders.AsEnumerable().Reverse().ToArray() });
        Assert.Equal(AudioRoot, RootOf(ProjectStore.Open(file.Path).Document, parent));
        var invalid = folders[0] with { ParentId = parent };
        JsonFile.Write(file.Path, file.Document with { Folders = [invalid, .. folders.Skip(1)] });
        Assert.Throws<InvalidDataException>(() => ProjectStore.Open(file.Path));
    }

    [Fact]
    public void AliasesAndScriptLabelsSurviveCollectBackupSaveAsAndTemplateReuse()
    {
        var file = Example();
        var original = Assert.Single(file.Document.Assets);
        Assert.Equal("背景", original.Name);
        Assert.Equal("sky.png", Path.GetFileName(original.Path));
        var collected = AssetCatalog.Collect(file);
        ProjectStore.Save(collected);
        var backup = ProjectStore.Backup(collected, 1);
        Check(ProjectStore.Restore(file, backup));
        var copy = ProjectCreationService.Create(root.FullName, collected.Document with { Name = "副本" }, collected);
        var library = new LibraryCatalog(root.FullName);
        var template = library.SaveTemplate("模板", collected);
        Directory.Delete(file.DirectoryPath, true);
        File.Delete(original.Path);
        var created = library.CreateProject(template, root.FullName, "实例");
        library.Delete(template);
        Check(ProjectStore.Open(copy.Path));
        Check(ProjectStore.Open(created.Path));
    }

    [Fact]
    public void GroupsRemapOnlyUsedFolderBranchesAndMergeMatchingPathsOnRepeatedInsertion()
    {
        var file = Example();
        var library = new LibraryCatalog(root.FullName);
        var graph = file.Document.Graph!;
        var entry = library.SaveGroup("夜空", file, graph, graph.Nodes.Select(node => node.Id).ToHashSet());
        var target = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("组合"));
        var existing = Create(target.Document, VisualRoot, "场景");
        var first = library.InsertGroup(entry, target with { Document = existing }, new([], []));
        Assert.Equal(3, first.Folders.Length);
        Assert.Equal(existing.Folders[0].Id, FolderOf(first, first.Assets[0]));
        Assert.NotEqual(file.Document.Assets[0].Id, first.Assets[0].Id);
        Assert.NotEqual(Scripts(file.Document).Single().Id, Scripts(first).Single().Id);
        Assert.DoesNotContain(first.Folders, f => file.Document.Folders.Any(source => source.Id == f.Id));
        var second = library.InsertGroup(entry, target with { Document = first }, first.Graph!);
        Assert.Equal(first.Folders, second.Folders);
        Assert.Equal(2, second.AssetFolderIds.Count);
        Assert.Equal(2, second.ScriptFolderIds.Count);
        ProjectStore.Save(target with { Document = second });
        library.Delete(entry);
        Directory.Delete(file.DirectoryPath, true);
        File.Delete(file.Document.Assets[0].Path);
        Check(ProjectStore.Open(target.Path));
    }

    private ProjectFile Example()
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("原件"));
        var png = Path.Combine(root.FullName, "sky.png");
        File.WriteAllText(png, "sky");
        file = AssetCatalog.Import(file, png, link: true);
        var asset = file.Document.Assets[0];
        var image = Node("Image") with { AssetId = asset.Id, Source = "" };
        var script = Node("Shader");
        var document = file.Document with { Graph = new([image, script], []) };
        var visual = Add(ref document, VisualRoot, "场景");
        var parent = Add(ref document, ScriptRoot, "夜景");
        var effect = Add(ref document, parent, "效果");
        Add(ref document, AudioRoot, "未使用");
        document = MoveAsset(RenameAsset(document, asset.Id, "背景"), asset.Id, visual);
        document = MoveScript(RenameScript(document, script.Id, "高光"), script.Id, effect);
        Assert.Equal("Shader", script.Label);
        Assert.Equal("sky.png", asset.Name);
        Assert.Equal(png, document.Assets[0].Path);
        return file with { Document = document };
    }

    private static void Check(ProjectFile file)
    {
        var document = file.Document;
        Assert.All(document.Assets, asset =>
        {
            Assert.Equal("背景", DisplayName(document, asset));
            Assert.False(asset.Linked);
            Assert.Equal("sky", File.ReadAllText(AssetCatalog.Resolve(file, asset)));
            Assert.Equal("场景", document.Folders.Single(f => f.Id == FolderOf(document, asset)).Name);
        });
        Assert.All(Scripts(document), script =>
        {
            Assert.Equal("高光", script.Label);
            Assert.Equal("source", script.Source);
            var effect = document.Folders.Single(f => f.Id == FolderOf(document, script));
            Assert.Equal("效果", effect.Name);
            Assert.Equal("夜景", document.Folders.Single(f => f.Id == effect.ParentId).Name);
        });
    }

    private static VisualNode Node(string kind) => new(Guid.NewGuid(), kind, kind, 0, 0) { Source = "source" };

    private static Guid Add(ref ProjectDocument document, Guid parent, string name)
    {
        document = Create(document, parent, name);
        return document.Folders[^1].Id;
    }

    public void Dispose() => root.Delete(true);
}
