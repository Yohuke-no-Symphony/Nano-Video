using System.Text.Json;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Desktop.Assets;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class AssetTransferTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-transfer-");

    [Fact]
    public void DirectoryImportTracksOnlyOwnedFilesAndRollsBackWithoutDeletingOriginals()
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("混合导入"));
        var assets = Path.Combine(file.DirectoryPath, "Assets");
        var local = Directory.CreateDirectory(Path.Combine(assets, "已在工程内")).FullName;
        var localMedia = Path.Combine(local, "节奏.wav");
        File.WriteAllText(localMedia, "original");
        var external = Directory.CreateDirectory(Path.Combine(root.FullName, "镜头")).FullName;
        var audio = Path.Combine(external, "音乐.wav");
        var note = Path.Combine(external, "说明.txt");
        File.WriteAllText(audio, "audio");
        File.WriteAllText(note, "notes");
        var orphan = Path.Combine(assets, "镜头.meta");
        File.WriteAllText(orphan, "external");
        var before = Directory.GetFileSystemEntries(assets, "*", SearchOption.AllDirectories).Order().ToArray();
        using (var transfer = new AssetTransfer(file))
        {
            var project = transfer.Import([local, external], AssetFolders.Root,
                TestContext.Current.CancellationToken);
            var folder = Assert.Single(transfer.CreatedDirectories);
            Assert.Equal(Path.Combine(assets, "镜头 2"), folder);
            Assert.Equal(2, project.Assets.Length);
            var media = Assert.Single(project.Assets, item => item.Name == "音乐.wav");
            Assert.StartsWith("Assets/", media.Path);
            Assert.Equal(localMedia, AssetCatalog.Resolve(file, Assert.Single(project.Assets, item => item.Name == "节奏.wav")));
            Assert.Equal(2, transfer.CreatedPaths.Count);
            Assert.All(transfer.CreatedPaths, path => Assert.Equal(folder, Path.GetDirectoryName(path)));
            Assert.All(transfer.CreatedPaths, path => Assert.True(File.Exists(path + ".meta")));
        }
        Assert.Equal(before, Directory.GetFileSystemEntries(assets, "*", SearchOption.AllDirectories).Order().ToArray());
        Assert.Equal("original", File.ReadAllText(localMedia));
        Assert.Equal("external", File.ReadAllText(orphan));
        Assert.Equal("audio", File.ReadAllText(audio));
        Assert.Equal("notes", File.ReadAllText(note));
    }

    private ProjectFile CreateRig()
    {
        var rig = new RigAsset(Guid.NewGuid(), 320, 180) { Bones = [new(Guid.NewGuid(), "Bone", default, 15)] };
        var owner = new ProjectResource(rig.Id, "Assets/Body.nvrig", JsonSerializer.Serialize(rig));
        var animation = new RigAnimation(Guid.NewGuid(), rig.Id, 1, []);
        var mask = new RigMask(Guid.NewGuid(), rig.Id);
        var state = new RigState(Guid.NewGuid(), "Walk", animation.Id);
        var layer = new RigAnimationLayer(Guid.NewGuid(), "Face", state.Id, [state], []) { MaskId = mask.Id };
        var controller = new RigAnimator(Guid.NewGuid(), rig.Id, 1, [layer]);
        var animator = new ProjectResource(controller.Id, "Assets/Move.nvcontroller", RigResources.Write(controller));
        return ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Copy") with
        {
            Resources =
            [
                owner, new(animation.Id, "Assets/Walk.nvanim", RigResources.Write(animation)),
                animator, new(mask.Id, "Assets/Face.nvasset", RigResources.Write(mask))
            ]
        });
    }

    [Fact]
    public void CopyingOnlyTheControllerKeepsReferencesToTheSameRigActionAndMask()
    {
        var file = CreateRig();
        var model = new AssetTreeViewModel();
        model.SetContext(file.Document, file);
        var original = RigResources.Read<RigAnimator>(file.Document.Resources.Single(RigResources.IsAnimator));
        using var transfer = new AssetTransfer(file);
        var document = transfer.Copy([model.Find(original.Id)!], AssetFolders.Root, TestContext.Current.CancellationToken);
        var path = Assert.Single(transfer.CreatedPaths);
        Assert.EndsWith("Move 2.nvcontroller", path);
        var next = ProjectStore.Open(ProjectStore.Persist(file with { Document = document }).Path).Document;
        transfer.Accept();
        var copy = RigResources.Get<RigAnimator>(next, transfer.FirstId!.Value);
        Assert.Equal(original.RigId, copy.RigId);
        Assert.Equal(original.Layers.Single().States.Single().AnimationId, copy.Layers.Single().States.Single().AnimationId);
        Assert.Equal(original.Layers.Single().MaskId, copy.Layers.Single().MaskId);
        Assert.Equal("Assets/Face.nvasset", next.Resources.Single(RigResources.IsMask).Path);
    }

    [Fact]
    public void CopyingAnActionTracksItsOwnFileAndMetadataForCancelUndoAndRedo()
    {
        var file = CreateRig();
        var model = new AssetTreeViewModel();
        model.SetContext(file.Document, file);
        var original = file.Document.Resources.Single(RigResources.IsAnimation);
        var row = model.Find(original.Id)!;
        var path = Path.Combine(file.DirectoryPath, original.Path);
        var copyPath = Path.Combine(file.DirectoryPath, "Assets/Walk 2.nvanim");
        var initial = File.ReadAllBytes(path);
        using (var cancelled = new AssetTransfer(file))
        {
            cancelled.Copy([row], AssetFolders.Root, TestContext.Current.CancellationToken);
            Assert.Equal(copyPath, Assert.Single(cancelled.CreatedPaths));
            Assert.True(File.Exists(copyPath + ".meta"));
        }
        Assert.False(File.Exists(copyPath));
        Assert.False(File.Exists(copyPath + ".meta"));
        Assert.Equal(initial, File.ReadAllBytes(path));
        using var transfer = new AssetTransfer(file);
        var next = transfer.Copy([row], AssetFolders.Root, TestContext.Current.CancellationToken);
        var history = new ImportedFiles(file, transfer.CreatedPaths, transfer.CreatedDirectories);
        transfer.Accept();
        var copy = next.Resources.Single(item => item.Id == transfer.FirstId);
        Assert.Equal("Assets/Walk 2.nvanim", copy.Path);
        Assert.Equal(RigResources.Read<RigAnimation>(original).RigId, RigResources.Read<RigAnimation>(copy).RigId);
        Assert.Equal(copy.Id, RigResources.Read<RigAnimation>(copy).Id);
        var copied = File.ReadAllBytes(copyPath);
        history.Restore(file, true);
        Assert.False(File.Exists(copyPath));
        Assert.False(File.Exists(copyPath + ".meta"));
        Assert.Equal(initial, File.ReadAllBytes(path));
        var redone = history.Restore(file with { Document = next }, false);
        Assert.Equal(copied, File.ReadAllBytes(copyPath));
        Assert.True(File.Exists(copyPath + ".meta"));
        Assert.False(TimelineFiles.HasExternalChanges(redone));
        var reopened = ProjectStore.Open(ProjectStore.Persist(redone).Path);
        Assert.Equal(2, reopened.Document.Resources.Count(RigResources.IsAnimation));
    }

    [Fact]
    public void ScriptBatchRemapsSelectedFilesAndLeavesTheMaskWhenTheControllerMovesOrIsDeleted()
    {
        var file = CreateRig();
        var original = file.Document.Resources.Single(RigResources.IsAnimator);
        var path = Path.Combine(file.DirectoryPath, original.Path);
        var baseline = File.ReadAllBytes(path);
        var source = RigResources.Read<RigAnimator>(original);
        var layer = source.Layers.Single();
        var copy = new EditorAssetPlan(file,
        [
            new(EditorAssetOperation.Copy, original.Id, "Assets/B.nvcontroller"),
            new(EditorAssetOperation.Copy, layer.MaskId!.Value, "Assets/B.nvasset"),
            new(EditorAssetOperation.Copy, layer.States.Single().AnimationId, "Assets/B.nvanim"),
            new(EditorAssetOperation.Copy, source.RigId, "Assets/B.nvrig")
        ]);
        var (copied, _) = copy.Apply();
        var clone = copied.Resources.Single(item => item.Path == "Assets/B.nvcontroller");
        var duplicate = RigResources.Read<RigAnimator>(clone);
        var copiedRig = copied.Resources.Single(item => item.Path == "Assets/B.nvrig");
        Assert.Equal(copiedRig.Id, duplicate.RigId);
        var action = copied.Resources.Single(item => item.Path == "Assets/B.nvanim");
        Assert.Equal(action.Id, duplicate.Layers.Single().States.Single().AnimationId);
        Assert.Equal(copiedRig.Id, RigResources.Read<RigAnimation>(action).RigId);
        var mask = copied.Resources.Single(item => item.Path == "Assets/B.nvasset");
        Assert.Equal(mask.Id, duplicate.Layers.Single().MaskId);
        Assert.Equal(copiedRig.Id, RigResources.Read<RigMask>(mask).RigId);
        Assert.NotEqual(layer.MaskId, mask.Id);
        Assert.Equal(mask.Id, RigResources.Read<RigMask>(mask).Id);
        Assert.False(TimelineFiles.HasExternalChanges(file with { Document = copied }));
        var move = new EditorAssetPlan(file with { Document = copied },
            [new(EditorAssetOperation.Move, clone.Id, "Assets/C.nvcontroller")]);
        var (moved, _) = move.Apply();
        Assert.Equal(mask.Path, moved.Resources.Single(item => item.Id == mask.Id).Path);
        var checkpoint = ProjectStore.Persist(file with { Document = moved });
        var remove = new EditorAssetPlan(checkpoint, [new(EditorAssetOperation.Delete, clone.Id)]);
        var (removed, history) = remove.Apply();
        Assert.DoesNotContain(removed.Resources, item => item.Id == clone.Id);
        Assert.Contains(removed.Resources, item => item.Id == mask.Id);
        Assert.True(File.Exists(Path.Combine(file.DirectoryPath, mask.Path)));
        Assert.False(File.Exists(Path.Combine(file.DirectoryPath, "Assets/C.nvcontroller")));
        history.Restore(checkpoint, true);
        var reopened = ProjectStore.Open(checkpoint.Path);
        Assert.Equal(mask.Id, RigResources.Get<RigAnimator>(reopened.Document, clone.Id).Layers.Single().MaskId);
        Assert.Equal(baseline, File.ReadAllBytes(path));
        Assert.Throws<InvalidDataException>(() => new EditorAssetPlan(reopened, [new(EditorAssetOperation.Delete, copiedRig.Id)]));
    }

    [Fact]
    public void ExportReviewIncludesTheReferencedRigOnlyWhenDependenciesAreEnabled()
    {
        var file = CreateRig();
        var original = file.Document.Resources.Single(RigResources.IsAnimation);
        var rig = RigResources.Read<RigAnimation>(original).RigId;
        var token = TestContext.Current.CancellationToken;
        var model = new AssetPackageViewModel(AssetPackage.Browse(file, token), [original.Id]);
        Assert.Equal([rig, original.Id], model.Selection);
        var path = Path.Combine(root.FullName, "Walk.nvpackage");
        var manifest = AssetPackage.Export(file, model.Selection, path, includeDependencies: false, token: token);
        Assert.Equal(["Assets/Body.nvrig", "Assets/Walk.nvanim"], manifest.Files.Select(item => item.Path));
        model.Dependencies = false;
        Assert.Equal([original.Id], model.Selection);
    }

    public void Dispose() => root.Delete(true);
}
