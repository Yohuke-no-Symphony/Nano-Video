using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests;

public sealed class EditableSubAssetTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-members-");
    private readonly Guid rig = Guid.NewGuid();
    private readonly Guid motion = Guid.NewGuid();
    private readonly Guid pose = Guid.NewGuid();

    private ProjectFile Create()
    {
        var bone = new RigBone(Guid.NewGuid(), "Arm", new(2, 2), 8);
        var parent = new RigAsset(rig, 32, 32) { Bones = [bone] };
        var animation = new RigAnimation(motion, rig, 2, []);
        var clip = new Clip(Guid.NewGuid(), "Actor", ClipKind.Rig, 0, 4)
        {
            Rig = new(rig) { AnimationId = motion, PoseId = pose, Loop = true }
        };
        var document = new ProjectDocument("Actor", 32, 32, new(30))
        {
            Resources =
            [
                new(rig, "Assets/Hero/arm.nvrig", JsonSerializer.Serialize(parent)),
                new(motion, "Assets/play.nvanim", RigResources.Write(animation)),
                new(pose, "Assets/rest.nvpose", JsonSerializer.Serialize(new RigPose(pose, rig, [])))
            ],
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Actor", TrackKind.Standard) { Clips = [clip] }] }
        };
        var embedded = RigSubAssets.Embed(document, new HashSet<Guid> { rig, motion, pose });
        return ProjectStore.Persist(new(Path.Combine(root.FullName, "Actor.nvproj"), embedded));
    }

    [Fact]
    public async Task MembersLiveOnlyInTheParentAndRemainUsableInSavedAndQueuedVersions()
    {
        var file = ProjectStore.Open(Create().Path);
        var parent = file.Document.Resources.Single(r => r.Id == rig);
        var path = AssetDisk.Resolve(root.FullName, parent.Path);
        Assert.DoesNotContain("SubAssets", parent.Source);
        Assert.Contains("SubAssets", File.ReadAllText(path));
        Assert.Empty(root.GetFiles("*.nvanim*", SearchOption.AllDirectories));
        Assert.DoesNotContain("rest.nv", File.ReadAllText(file.Path));
        var reader = AssetDatabase.Open(file);
        Assert.Equal(2, reader.GetSubAssets(rig).Length);
        Assert.All(reader.GetSubAssets(rig), child =>
        {
            Assert.False(child.Missing);
            Assert.Equal("Assets/Hero", child.Folder);
            Assert.Equal(parent.Path, reader.GUIDToAssetPath(child.Id));
        });
        Assert.Equal(motion, reader.LoadAsset<RigAnimation>(motion)!.Id);
        Assert.True(RigResources.IsPose(file.Document.Resources.Single(r => r.Id == pose)));
        Assert.False(TimelineFiles.HasExternalChanges(file));
        var versions = new ProjectVersions(file);
        using var frozen = await versions.FreezeAsync();
        frozen.Verify();
        var version = await versions.SaveAsync("Rig");
        using var history = await versions.OpenAsync(version.Id);
        Assert.Equal(pose, RigResources.Get<RigPose>(history.File.Document, pose).Id);
        history.Verify();
    }

    [Fact]
    public void SaveRefreshAndRenamePreserveSiblingsAndProtectAgainstExternalEdits()
    {
        var file = Create();
        var parent = file.Document.Resources.Single(r => r.Id == rig);
        var original = AssetDisk.Resolve(root.FullName, parent.Path);
        var moved = Path.Combine(root.FullName, "Assets", "renamed.nvrig");
        File.Move(original, moved);
        File.Move(original + ".meta", moved + ".meta");
        var refreshed = AssetDatabase.Refresh(file);
        Assert.All(refreshed.Document.Resources, r => Assert.Equal("Assets/renamed.nvrig", r.PhysicalPath));
        var changed = ChangeMotion(refreshed, 3);
        var saved = ProjectStore.Persist(changed);
        var reopened = ProjectStore.Open(saved.Path);
        Assert.Equal(3, RigResources.Get<RigAnimation>(reopened.Document, motion).Duration);
        Assert.Equal(pose, RigResources.Get<RigPose>(reopened.Document, pose).Id);
        var edited = ChangeMotion(reopened, 4);
        File.AppendAllText(moved, " ");
        Assert.Throws<IOException>(() => AssetDatabase.SaveResources(edited));
        Assert.Throws<IOException>(() => AssetDatabase.Refresh(edited));
        Assert.Equal(3, RigResources.Get<RigAnimation>(AssetDatabase.Refresh(reopened).Document, motion).Duration);
    }

    [Fact]
    public void SharingAMaskMovesItToTheRigAndReleasingItReturnsItToTheRemainingController()
    {
        var file = Create();
        var mask = new RigMask(Guid.NewGuid(), rig);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        ProjectResource Controller(Guid id, Guid? maskId)
        {
            var state = new RigState(Guid.NewGuid(), "Base", motion);
            var layer = new RigAnimationLayer(Guid.NewGuid(), "Base", state.Id, [state], []) { MaskId = maskId };
            return new(id, $"Assets/{id:N}.nvcontroller", RigResources.Write(new RigAnimator(id, rig, 2, [layer])));
        }
        var owner = Controller(first, mask.Id);
        var member = SubAssetStorage.Attach(owner, new(mask.Id, "Arm.nvasset", RigResources.Write(mask)));
        var shared = file.Document with { Resources = [.. file.Document.Resources, owner, member, Controller(second, mask.Id)] };
        file = ProjectStore.Persist(file with { Document = RigSubAssets.UpdateMaskOwners(shared, second) });
        var loaded = ProjectStore.Open(file.Path);
        Assert.Equal(rig, loaded.Document.Resources.Single(r => r.Id == mask.Id).SubAsset?.ParentId);
        var released = loaded.Document with
        {
            Resources = loaded.Document.Resources.Select(r => r.Id == first
                ? r with { Source = Controller(first, null).Source } : r).ToArray()
        };
        var saved = AssetDatabase.SaveResources(loaded with { Document = RigSubAssets.UpdateMaskOwners(released, first) });
        var refreshed = AssetDatabase.Refresh(loaded);
        Assert.Equal(second, refreshed.Document.Resources.Single(r => r.Id == mask.Id).SubAsset?.ParentId);
        Assert.Equal(mask.Id, RigResources.Get<RigMask>(ProjectStore.Open(saved.Path).Document, mask.Id).Id);
    }

    private ProjectFile ChangeMotion(ProjectFile file, int duration) => file with
    {
        Document = file.Document with
        {
            Resources = file.Document.Resources.Select(r => r.Id == motion
                ? r with { Source = RigResources.Write(new RigAnimation(motion, rig, duration, [])) } : r).ToArray()
        }
    };

    [Fact]
    public void LegacyPoseUpgradePreservesMetadataAndRollsBackAllMovesOnFailure()
    {
        var file = ProjectStore.Persist(new(Path.Combine(root.FullName, "Old.nvproj"), ProjectDocument.CreateDefault("Old")));
        var path = Path.Combine(root.FullName, "Assets", "rest.nvpose");
        var source = JsonSerializer.Serialize(new RigPose(pose, rig, []));
        File.WriteAllText(path, source);
        file = AssetDatabase.Refresh(file);
        var metadata = File.ReadAllText(path + ".meta");
        using (var plan = ProjectWritePlan.Prepare(file))
        {
            Assert.Throws<IOException>(() => plan.Commit(target =>
            {
                if (target == file.Path)
                {
                    throw new IOException("Rollback");
                }
            }));
        }
        Assert.Equal(source, File.ReadAllText(path));
        Assert.Equal(metadata, File.ReadAllText(path + ".meta"));
        var upgraded = ProjectStore.Open(ProjectStore.Persist(file).Path);
        Assert.False(File.Exists(path));
        Assert.Equal(".nvanim", upgraded.Document.Resources.Single(r => r.Id == pose).Extension);
        Assert.True(RigResources.IsPose(upgraded.Document.Resources.Single(r => r.Id == pose)));
        Assert.Equal(source, File.ReadAllText(Assert.Single(root.GetFiles("rest.nvpose", SearchOption.AllDirectories)).FullName));
    }

    public void Dispose() => root.Delete(true);
}
