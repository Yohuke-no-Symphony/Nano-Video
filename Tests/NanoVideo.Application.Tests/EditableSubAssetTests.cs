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
        return ProjectStore.Persist(new(Path.Combine(root.FullName, "Actor.nvproj"), document));
    }

    [Fact]
    public void LegacyOpenPreservesEmbeddedDataUntilACompleteSaveAndAvoidsNameCollisions()
    {
        var original = Create();
        var owner = original.Document.Resources.Single(r => r.Id == rig);
        var path = AssetDisk.Resolve(root.FullName, owner.Path);
        var other = Guid.NewGuid();
        var source = RigResources.Write(new RigAnimation(other, rig, 3, []));
        var content = JsonSerializer.Deserialize<JsonElement>(source);
        var items = JsonSerializer.Serialize(new[] { new { Id = other, Name = "idle.nvanim", Content = content } });
        var raw = "{\"SubAssets\":" + items + ",\"Extra\":42," + owner.Source[1..];
        File.WriteAllText(path, raw);
        var collision = Path.Combine(root.FullName, "Assets/Hero/arm/Actions/idle.nvanim");
        Directory.CreateDirectory(Path.GetDirectoryName(collision)!);
        File.WriteAllText(collision, RigResources.Write(new RigAnimation(Guid.NewGuid(), rig, 1, [])));
        var opened = ProjectStore.Open(original.Path);
        var action = opened.Document.Resources.Single(r => r.Id == other);
        Assert.NotEqual("idle.nvanim", action.Name);
        Assert.Equal(raw, File.ReadAllText(path));
        Assert.False(File.Exists(AssetDisk.Resolve(root.FullName, action.Path)));
        var refreshed = AssetDatabase.Refresh(opened);
        Assert.Equal(3, RigResources.Get<RigAnimation>(refreshed.Document, other).Duration);
        File.AppendAllText(path, " ");
        Assert.Throws<IOException>(() => ProjectStore.Persist(refreshed));
        Assert.False(File.Exists(AssetDisk.Resolve(root.FullName, action.Path)));
        File.WriteAllText(path, raw);
        var saved = ProjectStore.Open(ProjectStore.Persist(refreshed).Path);
        Assert.DoesNotContain("SubAssets", File.ReadAllText(path));
        Assert.Contains("\"Extra\":42", File.ReadAllText(path));
        Assert.Equal(source, saved.Document.Resources.Single(r => r.Id == other).Source);
        Assert.True(File.Exists(AssetDisk.Resolve(root.FullName, action.Path) + ".meta"));
    }

    [Fact]
    public async Task ActionsHaveIndependentMetadataAndRemainUsableInSavedAndQueuedVersions()
    {
        var file = ProjectStore.Open(Create().Path);
        var parent = file.Document.Resources.Single(r => r.Id == rig);
        var path = AssetDisk.Resolve(root.FullName, parent.Path);
        Assert.DoesNotContain("SubAssets", parent.Source);
        Assert.DoesNotContain("SubAssets", File.ReadAllText(path));
        Assert.Equal(2, root.GetFiles("*.nvanim", SearchOption.AllDirectories).Length);
        Assert.Equal(2, root.GetFiles("*.nvanim.meta", SearchOption.AllDirectories).Length);
        var reader = AssetDatabase.Open(file);
        Assert.Empty(reader.GetSubAssets(rig));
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
        Assert.Equal("Assets/renamed.nvrig", refreshed.Document.Resources.Single(r => r.Id == rig).Path);
        var unchanged = File.ReadAllBytes(moved);
        var action = AssetDisk.Resolve(root.FullName, refreshed.Document.Resources.Single(r => r.Id == motion).Path);
        var changed = ChangeMotion(refreshed, 3);
        var saved = ProjectStore.Persist(changed);
        var reopened = ProjectStore.Open(saved.Path);
        Assert.Equal(3, RigResources.Get<RigAnimation>(reopened.Document, motion).Duration);
        Assert.Equal(pose, RigResources.Get<RigPose>(reopened.Document, pose).Id);
        var edited = ChangeMotion(reopened, 4);
        Assert.Equal(unchanged, File.ReadAllBytes(moved));
        File.AppendAllText(action, " ");
        Assert.Throws<IOException>(() => AssetDatabase.SaveResources(edited));
        Assert.Throws<IOException>(() => AssetDatabase.Refresh(edited));
        Assert.Equal(3, RigResources.Get<RigAnimation>(AssetDatabase.Refresh(reopened).Document, motion).Duration);
    }

    [Fact]
    public void SharingAndReleasingAMaskDoesNotMoveItsFile()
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
        var member = new ProjectResource(mask.Id, "Assets/Hero/Masks/Arm.nvasset", RigResources.Write(mask));
        var shared = file.Document with { Resources = [.. file.Document.Resources, owner, member, Controller(second, mask.Id)] };
        file = ProjectStore.Persist(file with { Document = shared });
        var loaded = ProjectStore.Open(file.Path);
        Assert.Equal(member.Path, loaded.Document.Resources.Single(r => r.Id == mask.Id).Path);
        var released = loaded.Document with
        {
            Resources = loaded.Document.Resources.Select(r => r.Id == first
                ? r with { Source = Controller(first, null).Source } : r).ToArray()
        };
        var saved = AssetDatabase.SaveResources(loaded with { Document = released });
        var refreshed = AssetDatabase.Refresh(loaded);
        Assert.Equal(member.Path, refreshed.Document.Resources.Single(r => r.Id == mask.Id).Path);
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
