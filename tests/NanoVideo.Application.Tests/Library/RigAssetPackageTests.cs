using System.Text.Json;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests.Library;

public sealed class RigAssetPackageTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-rig-package-");
    private readonly Guid rig = Guid.NewGuid();
    private readonly Guid action = Guid.NewGuid();
    private readonly Guid pose = Guid.NewGuid();
    private readonly Guid mask = Guid.NewGuid();
    private readonly Guid controller = Guid.NewGuid();

    private ProjectFile Create()
    {
        var skeleton = new RigAsset(rig, 64, 64) { Bones = [new(Guid.NewGuid(), "Arm", default, 12)] };
        var state = new RigState(Guid.NewGuid(), "Wave", action);
        var layer = new RigAnimationLayer(Guid.NewGuid(), "Body", state.Id, [state], []) { MaskId = mask };
        var document = ProjectDocument.CreateDefault("Actor") with
        {
            Resources =
            [
                new(rig, "Assets/Actor.nvrig", JsonSerializer.Serialize(skeleton)),
                new(action, "Assets/Wave.nvanim", RigResources.Write(new RigAnimation(action, rig, 2, []))),
                new(pose, "Assets/Rest.nvanim", RigResources.Write(new RigAnimation(pose, rig, 0, []))),
                new(mask, "Assets/Arm.nvasset", RigResources.Write(new RigMask(mask, rig))),
                new(controller, "Assets/Body.nvcontroller", RigResources.Write(new RigAnimator(controller, rig, 2, [layer])))
            ]
        };
        return ProjectStore.Open(ProjectCreationService.Create(root.FullName, document).Path);
    }

    [Fact]
    public void SkeletonAndStaticActionCanBeTransferredAsSeparateFiles()
    {
        var source = Create();
        var target = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Target"));
        foreach (var id in new[] { rig, pose })
        {
            var path = Path.Combine(root.FullName, $"{id:N}.nvpackage");
            var manifest = AssetPackage.Export(source, [id], path, includeDependencies: id == rig);
            Assert.Equal(id, Assert.Single(manifest.Files).Id);
            if (id == pose)
            {
                Assert.Equal(rig, Assert.Single(manifest.External).Id);
            }
            var review = AssetPackage.Open(path).Review(target);
            using var plan = review.Prepare(new Dictionary<Guid, AssetImportAction> { [id] = AssetImportAction.Import });
            target = ProjectStore.Open(plan.Commit().Path);
            var resource = target.Document.Resources.Single(item => item.Id == id);
            Assert.Null(resource.Origin);
            Assert.True(File.Exists(AssetDisk.Resolve(target.DirectoryPath, resource.Path) + ".meta"));
        }
        Assert.Equal(2, target.Document.Resources.Length);
        Assert.Empty(AssetDatabase.Open(target).GetSubAssets(rig));
        Assert.Equal(rig, RigResources.Get<RigPose>(target.Document, pose).RigId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CopyingControllerReusesExistingAssetsUnlessMaskIsExplicitlyCopied(bool copyMask)
    {
        var source = Create();
        var path = Path.Combine(root.FullName, "Body.nvpackage");
        var manifest = AssetPackage.Export(source, [controller], path);
        Assert.Equal(controller, Assert.Single(manifest.Files, file => file.IsRoot).Id);
        Assert.Equal(new[] { controller, rig, action, mask }.Order(), manifest.Files.Select(file => file.Id).Order());
        Assert.All(manifest.Files, file => Assert.Null(file.Origin));
        var review = AssetPackage.Open(path).Review(source);
        var choices = review.Items.ToDictionary(item => item.Id, item => item.Suggested);
        choices[controller] = AssetImportAction.Copy;
        if (copyMask)
        {
            choices[mask] = AssetImportAction.Copy;
        }
        using var plan = review.Prepare(choices);
        var result = ProjectStore.Open(plan.Commit().Path);
        Assert.Equal(copyMask ? 2 : 1, plan.ImportedAssets.Count);
        var copy = RigResources.Get<RigAnimator>(result.Document, plan.ImportedAssets[controller]);
        Assert.Equal(rig, copy.RigId);
        var layer = Assert.Single(copy.Layers);
        Assert.Equal(action, Assert.Single(layer.States).AnimationId);
        Assert.Equal(copyMask ? plan.ImportedAssets[mask] : mask, layer.MaskId);
        Assert.Equal(mask, RigResources.Get<RigAnimator>(result.Document, controller).Layers[0].MaskId);
        Assert.Empty(AssetDatabase.Open(result).GetSubAssets(copy.Id));
        foreach (var id in plan.ImportedAssets.Values)
        {
            var resource = result.Document.Resources.Single(item => item.Id == id);
            Assert.Null(resource.Origin);
            Assert.True(File.Exists(AssetDisk.Resolve(result.DirectoryPath, resource.Path) + ".meta"));
        }
    }

    public void Dispose() => root.Delete(true);
}
