using System.IO.Compression;
using System.Text.Json;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests.Library;

public sealed class SubAssetPackageTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-members-");
    private readonly Guid rig = Guid.NewGuid();
    private readonly Guid action = Guid.NewGuid();
    private readonly Guid idle = Guid.NewGuid();
    private readonly Guid controller = Guid.NewGuid();
    private readonly Guid mask = Guid.NewGuid();

    private ProjectFile Create()
    {
        var skeleton = new RigAsset(rig, 128, 128) { Bones = [new(Guid.NewGuid(), "Root", default, 18)] };
        var parent = new ProjectResource(rig, "Assets/Body.nvrig", JsonSerializer.Serialize(skeleton));
        var state = new RigState(Guid.NewGuid(), "Walk", action);
        var layer = new RigAnimationLayer(Guid.NewGuid(), "Body", state.Id, [state], []) { MaskId = mask };
        var animator = new ProjectResource(controller, "Assets/Move.nvcontroller",
            RigResources.Write(new RigAnimator(controller, rig, 3, [layer])));
        ProjectResource Animation(Guid id, string name) =>
            SubAssetStorage.Attach(parent, new(id, name, RigResources.Write(new RigAnimation(id, rig, 3, []))));
        var document = ProjectDocument.CreateDefault("Source") with
        {
            Resources =
            [
                parent, Animation(action, "Walk.nvanim"), Animation(idle, "Idle.nvanim"), animator,
                SubAssetStorage.Attach(animator, new(mask, "Face.nvasset", RigResources.Write(new RigMask(mask, rig))))
            ]
        };
        return ProjectStore.Open(ProjectCreationService.Create(root.FullName, document).Path);
    }

    [Fact]
    public void ExportingOneActionIncludesOnlyItsContainerAndImportsNoSiblings()
    {
        var file = Create();
        var path = Path.Combine(root.FullName, "action.nvpackage");
        var manifest = AssetPackage.Export(file, [action], path);
        Assert.Equal([rig, action], manifest.Files.Select(item => item.Id));
        Assert.Equal(new AssetMember(rig, "Walk.nvanim"), manifest.Files.Last().SubAsset);
        var target = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Target"));
        var review = AssetPackage.Open(path).Review(target);
        using var plan = review.Prepare(review.Items.ToDictionary(item => item.Id, item => item.Suggested));
        var next = ProjectStore.Open(plan.Commit().Path);
        Assert.Equal(2, next.Document.Resources.Length);
        var member = next.Document.Resources.Single(item => item.Id == action);
        Assert.Equal("Assets/Body.nvrig/Walk.nvanim", member.Path);
        Assert.Equal(rig, member.SubAsset!.ParentId);
        Assert.Equal(action, RigResources.Get<RigAnimation>(next.Document, action).Id);
        Assert.False(Directory.Exists(Path.Combine(next.DirectoryPath, member.PhysicalPath)));
        Assert.DoesNotContain(idle.ToString(), File.ReadAllText(Path.Combine(next.DirectoryPath, member.PhysicalPath)));
    }

    [Fact]
    public void UpdatingAnActionPreservesTheOtherContentsAndTracksOnlyTheParentForUndo()
    {
        var file = Create();
        var updated = file.Document with
        {
            Resources = file.Document.Resources.Select(item => item.Id == action
                ? item with { Source = RigResources.Write(new RigAnimation(action, rig, 6, [])) } : item).ToArray()
        };
        var path = Path.Combine(root.FullName, "update.nvpackage");
        AssetPackage.Export(file with { Document = updated }, [action], path, includeDependencies: false);
        var review = AssetPackage.Open(path).Review(file);
        Assert.Equal(AssetImportAction.Update, Assert.Single(review.Items).Suggested);
        using var plan = review.Prepare(new Dictionary<Guid, AssetImportAction> { [action] = AssetImportAction.Update });
        Assert.Equal(Path.Combine(file.DirectoryPath, "Assets/Body.nvrig"), Assert.Single(plan.ReplacedAssets));
        var next = ProjectStore.Open(plan.Commit().Path);
        Assert.Equal(6, RigResources.Get<RigAnimation>(next.Document, action).Duration.TotalSeconds);
        foreach (var original in file.Document.Resources.Where(item => item.Id != action))
        {
            Assert.Equal(original.Source, next.Document.Resources.Single(item => item.Id == original.Id).Source);
        }
    }

    [Fact]
    public void CopyingAControllerGivesItsMaskANewIdWithoutDuplicatingTheRigOrActions()
    {
        var file = Create();
        var path = Path.Combine(root.FullName, "controller.nvpackage");
        var manifest = AssetPackage.Export(file, [controller], path);
        Assert.DoesNotContain(manifest.Files, item => item.Id == idle);
        var review = AssetPackage.Open(path).Review(file);
        var choices = review.Items.ToDictionary(item => item.Id, item => item.Suggested);
        choices[controller] = AssetImportAction.Copy;
        var skipped = new Dictionary<Guid, AssetImportAction>(choices) { [mask] = AssetImportAction.Skip };
        Assert.Equal([mask], review.MissingDependencies(skipped));
        using var plan = review.Prepare(choices);
        var mapping = plan.ImportedAssets;
        Assert.Equal(2, mapping.Count);
        Assert.NotEqual(mask, mapping[mask]);
        var next = ProjectStore.Open(plan.Commit().Path);
        var copy = RigResources.Get<RigAnimator>(next.Document, mapping[controller]);
        Assert.Equal(rig, copy.RigId);
        Assert.Equal(mapping[mask], copy.Layers.Single().MaskId);
        Assert.Equal(action, copy.Layers.Single().States.Single().AnimationId);
        var child = next.Document.Resources.Single(item => item.Id == mapping[mask]);
        Assert.Equal(new AssetMember(copy.Id, "Face.nvasset"), child.SubAsset);
        Assert.Equal("Assets/Move 2.nvcontroller/Face.nvasset", child.Path);
        Assert.Equal(mask, RigResources.Get<RigAnimator>(next.Document, controller).Layers.Single().MaskId);
        Assert.Equal(mapping[mask], RigResources.Read<RigMask>(child).Id);
    }

    [Fact]
    public void MemberRequiresAnExactContainerPathAndMatchingParentId()
    {
        var file = Create();
        var path = Path.Combine(root.FullName, "invalid.nvpackage");
        var manifest = AssetPackage.Export(file, [action], path);
        using (var archive = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var entries = manifest.Files.Select(item => item.Id == action
                ? item with { SubAsset = new(controller, item.SubAsset!.Name) } : item).ToArray();
            archive.GetEntry("package.json")!.Delete();
            using var stream = archive.CreateEntry("package.json").Open();
            JsonSerializer.Serialize(stream, manifest with { Files = entries });
        }
        Assert.Throws<InvalidDataException>(() => AssetPackage.Open(path));
    }

    [Fact]
    public void ExistingExternalActionsSatisfyAControllerOnlyPackageAndAChangedContainerBlocksImport()
    {
        var file = Create();
        var path = Path.Combine(root.FullName, "external.nvpackage");
        var manifest = AssetPackage.Export(file, [controller], path, includeDependencies: false);
        Assert.Contains(manifest.External, item => item.Id == action);
        var review = AssetPackage.Open(path).Review(file);
        var choices = review.Items.ToDictionary(item => item.Id, _ => AssetImportAction.Copy);
        Assert.Empty(review.MissingDependencies(choices));
        var physical = Path.Combine(file.DirectoryPath, file.Document.Resources.Single(item => item.Id == action).PhysicalPath);
        File.AppendAllText(physical, " ");
        Assert.Throws<IOException>(() => review.Prepare(choices));
        Assert.False(File.Exists(Path.Combine(file.DirectoryPath, "Assets/Move 2.nvcontroller")));
    }

    [Fact]
    public void CopyingTheRigAndReplacingAnExcludedParentBothUseTheNewContainer()
    {
        var file = Create();
        var path = Path.Combine(root.FullName, "rig.nvpackage");
        AssetPackage.Export(file, [rig], path);
        var review = AssetPackage.Open(path).Review(file);
        using var plan = review.Prepare(review.Items.ToDictionary(item => item.Id, _ => AssetImportAction.Copy));
        var copy = ProjectStore.Open(plan.Commit().Path);
        var newRig = plan.ImportedAssets[rig];
        foreach (var id in new[] { action, idle })
        {
            var member = copy.Document.Resources.Single(item => item.Id == plan.ImportedAssets[id]);
            Assert.Equal(newRig, member.SubAsset!.ParentId);
            Assert.Equal(newRig, RigResources.Read<RigAnimation>(member).RigId);
        }
        var single = Path.Combine(root.FullName, "one.nvpackage");
        AssetPackage.Export(file, [action], single, includeDependencies: false);
        var missing = AssetPackage.Open(single).Review(copy);
        Assert.Throws<InvalidDataException>(() => missing.WithReplacements(new Dictionary<Guid, Guid> { [rig] = controller }));
        var external = missing
            .WithReplacements(new Dictionary<Guid, Guid> { [rig] = newRig });
        using var insert = external.Prepare(new Dictionary<Guid, AssetImportAction> { [action] = AssetImportAction.Copy });
        var next = ProjectStore.Open(insert.Commit().Path);
        var added = next.Document.Resources.Single(item => item.Id == insert.ImportedAssets[action]);
        Assert.Equal("Assets/Body 2.nvrig/Walk 2.nvanim", added.Path);
        Assert.Equal(new AssetMember(newRig, "Walk 2.nvanim"), added.SubAsset);
        Assert.Equal(newRig, RigResources.Read<RigAnimation>(added).RigId);
    }

    public void Dispose() => root.Delete(true);
}
