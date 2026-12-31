using System.Text.Json;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Export.Worker;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class RigPipelineTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-rig-");
    private readonly RigBone shoulder = new(Guid.NewGuid(), "Shoulder", new(6, 4), 10);
    private readonly Guid arm = Guid.NewGuid();
    private readonly Guid wrist = Guid.NewGuid();

    private RigAsset Character() => new(Guid.NewGuid(), 40, 30)
    {
        Bones = [new RigBone(arm, "Arm", new(10, 0), 10) { ParentId = shoulder.Id }, shoulder],
        Constraints = [new(wrist, "Wrist", arm, new(16, 14))]
    };

    [Fact]
    public void TwoBoneTargetLimitsWeightsAndSkinningAreDeterministic()
    {
        var rig = Character();
        var binding = new RigBinding(rig);
        var target = binding.Evaluate(new(rig.Id), 0);
        Assert.Empty(target.Unreachable);
        var finger = new RigVertex(new(26, 4), new(1, 1), [new(arm, 1)]);
        Assert.Equal(finger.Position, binding.Skin(finger, binding.Bind));
        Assert.Equal(16, binding.Skin(finger, target).X, 8);
        Assert.Equal(14, binding.Skin(finger, target).Y, 8);
        var skin = binding.Skin(finger with { Weights = [new(arm, .5), new(shoulder.Id, .5)] }, target);
        Assert.Equal(21, skin.X, 8);
        Assert.Equal(9, skin.Y, 8);
        var off = binding.Evaluate(new RigInstance(rig.Id).With(RigChannels.Weight(wrist), 0), 0);
        Assert.Equal(finger.Position, binding.Skin(finger, off));
        var far = binding.Evaluate(new RigInstance(rig.Id).With(RigChannels.Target(wrist), new Vector2(100, 4)), 0);
        Assert.Contains(wrist, far.Unreachable);
        Assert.Equal(26, binding.Skin(finger, far).X, 8);
        var constrained = new RigBinding(rig with { Bones = [shoulder, rig.Bones[0] with { MaxRotation = 35 }] });
        Assert.Contains(wrist, constrained.Evaluate(new(rig.Id), 0).Unreachable);
        Assert.Equal(90, binding.Evaluate(new(rig.Id), 0).Joints[arm].Rotation, 8);
    }

    [Fact]
    public void SplitStretchAndTrimPreserveSourceAnimationAndLocalOverrides()
    {
        var rig = Character();
        var key = RigChannels.Target(wrist);
        var animation = new RigAnimation(Guid.NewGuid(), rig.Id, 8, [new(key,
            [new(0, new Vector2(5, 4)), new(8, new Vector2(13, 12))])]);
        var clip = new Clip(Guid.NewGuid(), "Rig", ClipKind.Rig, 1, 4)
        {
            Rig = new(rig.Id) { AnimationId = animation.Id, Loop = true },
            Curves = [new(RigChannels.Rotation(arm), [new(0, 0), new(4, 60)])],
            SourceIn = .25, Speed = 1.5
        };
        var sequence = new TimelineSequence
        {
            Tracks = [new(Guid.NewGuid(), "Rig", TrackKind.Standard) { Clips = [clip] }]
        };
        var split = TimelineEdit.Split(sequence, clip.Id, 2);
        var right = split.Tracks[0].Clips[1];
        Assert.Equal(1.75, right.SourceIn.TotalSeconds);
        var trimmed = TimelineEdit.Resize(split, right.Id, 3, 2);
        var stretched = TimelineEdit.Resize(trimmed, right.Id, 3, 4, stretch: true).Tracks[0].Clips[1];
        Assert.Equal(3.25, stretched.SourceIn.TotalSeconds);
        Assert.Equal(.75, stretched.Speed);
        var binding = new RigBinding(rig);
        RigFrame At(Clip c, double time) =>
            binding.Evaluate(LayerChannels.At(c, time - c.Start).Rig!, c.SourceTime(time), animation: animation);
        Assert.Equal(At(clip, 4).Values, At(stretched, 5).Values);
        Assert.Equal(At(clip, 2).Joints, At(right, 2).Joints);
    }

    [Fact]
    public void SwappingContentSuspendsAndRestoresRigKeysAndDependencies()
    {
        var rig = Character();
        var original = new RigInstance(rig.Id) { AnimationId = Guid.NewGuid(), Loop = true };
        var clip = new Clip(Guid.NewGuid(), "Character", ClipKind.Rig, 0, 5)
        {
            Rig = original, Speed = 1.5, SourceIn = 1,
            Curves = [new(RigChannels.Rotation(arm), [new(0, 4), new(5, 25)])]
        };
        var sequence = new TimelineSequence
        {
            Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] }]
        };
        var empty = ClipComponents.ReplaceContent(sequence, clip.Id, null);
        var inactive = empty.Tracks[0].Clips.Single();
        Assert.Null(inactive.Rig);
        Assert.Empty(inactive.Curves);
        Assert.Equal(original, Assert.Single(inactive.SuspendedRigs!).Instance);
        var document = new ProjectDocument("Project", 40, 30, new(30)) { Sequence = empty };
        Assert.Contains(original.AnimationId!.Value, ResourceReferences.Dependencies(document, document.TimelineId));
        var adjusted = TimelineEdit.Resize(empty, clip.Id, 1, 4);
        var restored = ClipComponents.ReplaceContent(adjusted, clip.Id, new RigContent { Instance = new(rig.Id) });
        var active = restored.Tracks[0].Clips.Single();
        Assert.Null(active.SuspendedRigs);
        Assert.Equal(original, active.Rig);
        Assert.Equal(2.5, active.SourceIn.TotalSeconds);
        Assert.Equal(1.5, active.Speed);
        Assert.Equal(clip.Curves[0].Evaluate(3), Assert.Single(active.Curves).Evaluate(2));
    }

    [Fact]
    public void MeshBrushPreservesLockedWeightsAndInsertedUvs()
    {
        var rig = Character();
        var mesh = RigMesh.Grid(shoulder.Id, default, new(8, 8));
        var center = RigMeshTools.Insert(mesh, new(4, 4));
        Assert.Equal(new Vector2(.5, .5), center.Vertices[^1].UV);
        Assert.Equal(12, center.Indices.Length);
        Assert.All(center.Indices.Chunk(3), face => Assert.Contains(4, face));
        Assert.Throws<InvalidDataException>(() => RigMeshTools.Insert(mesh, default));
        var inserted = RigMeshTools.Insert(mesh, new(2, 2));
        Assert.Equal(new Vector2(.25, .25), inserted.Vertices[^1].UV);
        var painted = RigMeshTools.Paint(inserted.Vertices[^1], arm, .75, rig.Bones, new HashSet<Guid>());
        Assert.Equal(1, painted.Weights.Sum(w => w.Weight), 8);
        Assert.Equal(.75, painted.Weights.Single(w => w.BoneId == arm).Weight);
        Assert.Equal(painted, RigMeshTools.Paint(painted, arm, 0, rig.Bones, new HashSet<Guid> { arm }));
        var smoothed = RigMeshTools.Smooth(inserted with
        {
            Vertices = [.. inserted.Vertices[..^1], painted]
        }, new HashSet<Guid> { arm });
        Assert.Equal(.75, smoothed.Vertices[^1].Weights.Single(w => w.BoneId == arm).Weight);
        var removed = RigMeshTools.Delete(inserted, 4);
        Assert.Equal(3, removed.Indices.Length);
        Assert.Equal(mesh.Indices.Length, RigMeshTools.ToggleTriangle(removed, 0, 1, 2).Indices.Length);
    }

    [Fact]
    public void BadTopologyAndBrokenParentReferencesAreRejected()
    {
        var rig = Character();
        Assert.Throws<InvalidDataException>(() => new RigBinding(rig with
        {
            Bones = [shoulder with { ParentId = arm }, rig.Bones[0]]
        }));
        var grid = RigMesh.Grid(arm, default, new(1, 1));
        var slot = new RigSlot(Guid.NewGuid(), "Cloth", Guid.NewGuid(), grid);
        Assert.Throws<InvalidDataException>(() => new RigBinding(rig with
        {
            Slots = [slot with { Mesh = grid with { Indices = [0, 1, 4] } }]
        }));
        grid.Vertices[1] = grid.Vertices[1] with { Weights = [] };
        Assert.Throws<InvalidDataException>(() => new RigBinding(rig with { Slots = [slot] }));
    }

    [Fact]
    public void InvalidActionCannotReachEditorScrubbingOrPlayback()
    {
        var rig = Character();
        var key = RigChannels.Target(wrist);
        void Reject(AnimationCurve curve)
        {
            var action = new RigAnimation(Guid.NewGuid(), rig.Id, 1, [curve]);
            var file = new ProjectResource(action.Id, "Assets/Broken.nvanim", JsonSerializer.Serialize(action));
            var error = Assert.Throws<InvalidDataException>(() => RigResources.Read<RigAnimation>(file));
            Assert.Contains(file.Path, error.Message);
        }
        Reject(new(key, [null!]));
        Reject(new(key, [new(0, 1)]));
        Reject(new(key, [new(0, new Vector2(1, 2)), new(0, new Vector2(2, 1))]));
    }

    private (ProjectFile File, RigAsset Rig, ProjectAsset Green) CreateCharacterProject()
    {
        var assets = root.CreateSubdirectory("source/Assets");
        ProjectAsset Image(string name, SKColor color)
        {
            using var bitmap = new SKBitmap(8, 8);
            bitmap.Erase(color);
            using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(Path.Combine(assets.FullName, name), encoded.ToArray());
            return new(Guid.NewGuid(), AssetKind.Image, "Assets/" + name);
        }
        var red = Image("a.png", SKColors.Red);
        var green = Image("b.png", SKColors.Lime);
        var mesh = RigMesh.Grid(shoulder.Id, new(4, 4), new(16, 16)) with { Indices = [0, 1, 2] };
        var slot = new RigSlot(Guid.NewGuid(), "Hand", red.Id, mesh) { Alternatives = [green.Id] };
        var rig = Character() with { Slots = [slot] };
        var animation = new RigAnimation(Guid.NewGuid(), rig.Id, 2,
            [new(RigChannels.Image(slot.Id), [new(0, 0), new(1, 1)])]);
        var pose = new RigPose(Guid.NewGuid(), rig.Id, new() { [RigChannels.Weight(wrist)] = 0 });
        var clip = new Clip(Guid.NewGuid(), "Actor", ClipKind.Rig, 0, 4)
        {
            Rig = new(rig.Id) { AnimationId = animation.Id, PoseId = pose.Id, Loop = true },
            Curves = [new(RigChannels.Position(shoulder.Id), [new(0, new Vector2(2, 0))])]
        };
        var document = new ProjectDocument("Character", 40, 30, new(30))
        {
            Assets = [red, green],
            Resources =
            [
                new(rig.Id, "Assets/actor.nvrig", JsonSerializer.Serialize(rig)),
                new(animation.Id, "Assets/wave.nvanim", JsonSerializer.Serialize(animation)),
                new(pose.Id, "Assets/rest.nvpose", JsonSerializer.Serialize(pose))
            ],
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Actor", TrackKind.Standard) { Clips = [clip] }] }
        };
        var file = ProjectStore.Persist(new(Path.Combine(assets.Parent!.FullName, "actor.nvproj"), document));
        return (ProjectStore.Open(file.Path), rig, green);
    }

    [Fact]
    public async Task AnimationSurvivesVariantProjectionSelectedCopiesAndVersionRestore()
    {
        var (source, rig, green) = CreateCharacterProject();
        var original = source.Document;
        var versions = new ProjectVersions(source);
        var checkpoint = await versions.SaveAsync("Character");
        var variant = await CompositionVariants.CreateAsync(source, original.TimelineId, "Variant");
        var saved = ProjectStore.Persist(source with { Document = variant });
        saved = ProjectStore.Open(saved.Path);
        var originalClip = original.Sequence.Tracks[0].Clips[0];
        var variantClip = saved.Document.Sequence.Tracks[0].Clips[0];
        Assert.NotEqual(originalClip.Id, variantClip.Id);
        Assert.Equal(originalClip.Rig!.RigId, variantClip.Rig!.RigId);
        Assert.False((await CompositionVariants.CheckAsync(saved, saved.Document.TimelineId)).HasChanges);
        var copy = TimelineFiles.Create(saved.Document, "Independent", saved.Document.TimelineId);
        var independent = copy.Sequence.Tracks[0].Clips[0];
        Assert.NotEqual(variantClip.Id, independent.Id);
        Assert.Null(copy.Timelines.Single(t => t.Id == copy.TimelineId).Variant);
        Assert.NotSame(variantClip.Rig.Overrides, independent.Rig!.Overrides);
        using (var cloned = await FramePipeline.LoadAsync(saved with { Document = copy }, default))
        {
            Assert.Equal(SKColors.Lime, (await Draw(cloned, 30))[8 * 40 + 8]);
        }

        var ids = original.Resources.Select(r => r.Id).Append(original.TimelineId).Append(green.Id)
            .ToDictionary(id => id, _ => Guid.NewGuid());
        var selection = new ProjectSelectionCopy(original, ids);
        var duplicate = selection.Timeline(original.TimelineId, "Mapped", "Assets/Mapped.nvtimeline");
        var mapped = duplicate.Sequence.Tracks[0].Clips[0].Rig!;
        Assert.Equal(ids[rig.Id], mapped.RigId);
        Assert.Equal(ids[originalClip.Rig.AnimationId!.Value], mapped.AnimationId);
        Assert.Equal(ids[originalClip.Rig.PoseId!.Value], mapped.PoseId);
        var copiedResources = original.Resources.Select(r => r with
        {
            Id = ids[r.Id], Source = selection.ResourceSource(r)
        }).ToArray();
        var remapped = original with { Resources = copiedResources };
        var binding = new RigPlayback(remapped, mapped);
        Assert.Equal(ids[green.Id], binding.Evaluate(mapped, 1).Image(binding.Binding.Asset.Slots.Single()));
        Assert.Equal(rig.Slots[0].Id, binding.Binding.Asset.Slots[0].Id);

        var altered = saved.Document.Resources.Select(r => r.Id == rig.Id ? r with
        {
            Source = JsonSerializer.Serialize(rig with { Slots = [rig.Slots[0] with { Hidden = true }] })
        } : r).ToArray();
        var changed = ProjectStore.Persist(saved with { Document = saved.Document with { Resources = altered } });
        using (var current = await FramePipeline.LoadAsync(changed, default))
        {
            Assert.NotEqual(SKColors.Lime, (await Draw(current, 30))[8 * 40 + 8]);
        }
        using var snapshot = await versions.OpenAsync(checkpoint.Id);
        using var restored = await FramePipeline.LoadAsync(snapshot.File, default);
        Assert.Equal(SKColors.Lime, (await Draw(restored, 30))[8 * 40 + 8]);
    }

    [Fact]
    public async Task MovedAndRenamedResourcesKeepBindingsAndAnimatedTextureReferences()
    {
        var (source, rig, green) = CreateCharacterProject();
        var target = Directory.CreateDirectory(Path.Combine(source.DirectoryPath, "Assets", "Reorganized"));
        var paths = source.Document.Resources.Select(r => r.Path).Concat(source.Document.Assets.Select(a => a.Path));
        foreach (var relative in paths)
        {
            var original = Path.Combine(source.DirectoryPath, relative);
            var moved = Path.Combine(target.FullName, "New " + Path.GetFileName(original));
            File.Move(original, moved);
            File.Move(original + ".meta", moved + ".meta");
        }
        var reopened = ProjectStore.Open(source.Path);
        Assert.All(reopened.Document.Resources, r => Assert.StartsWith("Assets/Reorganized/New ", r.Path));
        Assert.All(reopened.Document.Assets, a => Assert.StartsWith("Assets/Reorganized/New ", a.Path));
        var instance = reopened.Document.Sequence.Tracks[0].Clips.Single().Rig!;
        Assert.Equal(rig.Id, instance.RigId);
        Assert.Contains(green.Id, RigResources.Get<RigAsset>(reopened.Document, rig.Id).Images());
        using var playback = await FramePipeline.LoadAsync(reopened, default);
        Assert.Equal(SKColors.Red, (await Draw(playback, 0))[8 * 40 + 8]);
        Assert.Equal(SKColors.Lime, (await Draw(playback, 30))[8 * 40 + 8]);
    }

    [Fact]
    public async Task MissingAlternativeBlocksPlaybackOnlyWhenTheContentIsActive()
    {
        var (source, rig, green) = CreateCharacterProject();
        var document = source.Document;
        var broken = document with { Assets = document.Assets.Where(a => a.Id != green.Id).ToArray() };
        await Assert.ThrowsAsync<InvalidDataException>(() => FramePipeline.LoadAsync(source with { Document = broken }, default));
        var clip = document.Sequence.Tracks[0].Clips.Single();
        var disabled = broken with
        {
            Sequence = TimelineProperties.ChangeClip(broken.Sequence, clip.Id, c => c with { ContentDisabled = true })
        };
        Assert.True(ResourceReferences.IsReferenced(disabled, rig.Id));
        Assert.True(ResourceReferences.IsReferenced(disabled, green.Id));
        using var passive = await FramePipeline.LoadAsync(source with { Document = disabled }, default);
        Assert.NotEqual(SKColors.Lime, (await Draw(passive, 30))[8 * 40 + 8]);
    }

    [Fact]
    public async Task RetargetedMotionKeepsTheSourceRigForEditingButOnlyExportsTargetTextures()
    {
        var (source, origin, green) = CreateCharacterProject();
        var document = source.Document;
        var original = document.Assets.Single(a => a.Id == origin.Slots[0].ImageId);
        var image = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, "Assets/target.png");
        var originalPath = Path.Combine(source.DirectoryPath, original.Path);
        var targetPath = Path.Combine(source.DirectoryPath, image.Path);
        File.Copy(originalPath, targetPath);
        var slot = origin.Slots[0] with { Id = Guid.NewGuid(), ImageId = image.Id };
        var constraint = origin.Constraints[0] with { Id = Guid.NewGuid() };
        var target = origin with { Id = Guid.NewGuid(), Slots = [slot], Constraints = [constraint] };
        var clip = document.Sequence.Tracks[0].Clips.Single();
        var mapped = clip.Rig! with
        {
            RigId = target.Id,
            Mapping = new() { [origin.Slots[0].Id] = slot.Id, [wrist] = constraint.Id }
        };
        document = document with
        {
            Assets = [.. document.Assets, image],
            Resources = [.. document.Resources, new(target.Id, "Assets/target.nvrig", JsonSerializer.Serialize(target))],
            Sequence = TimelineProperties.ChangeClip(document.Sequence, clip.Id, c => c with { Rig = mapped })
        };
        var file = ProjectStore.Persist(source with { Document = document });
        var archive = Path.Combine(root.FullName, "mapped.nvpackage");
        var package = AssetPackage.Export(file, [document.TimelineId], archive);
        Assert.Contains(package.Files, f => f.Id == origin.Id);
        Assert.Contains(package.Files, f => f.Id == original.Id);
        using (var editable = await new ProjectVersions(file).FreezeAsync())
        {
            Assert.Contains(editable.File.Document.Resources, r => r.Id == origin.Id);
            Assert.Contains(editable.File.Document.Assets, a => a.Id == original.Id);
        }

        File.Move(originalPath, Path.Combine(root.FullName, "original.png"));
        await Assert.ThrowsAsync<InvalidDataException>(() => new ProjectVersions(file).FreezeAsync());
        var timeline = file.Document.Sequence;
        var both = timeline with { Tracks = [.. timeline.Tracks, new(Guid.NewGuid(), "Source", TrackKind.Standard)
        {
            Clips = [clip with { Id = Guid.NewGuid() }]
        }] };
        var active = file with { Document = file.Document with { Sequence = both } };
        var sourceError = await Assert.ThrowsAsync<InvalidDataException>(() => VersionExport.FreezeAsync(active, false));
        Assert.Contains(original.Path, sourceError.Message);
        var missingRig = file.Document.Resources.Select(r => r.Id == origin.Id ? r with { Missing = true } : r).ToArray();
        var mappedOnly = file with { Document = file.Document with { Resources = missingRig } };
        using (var preview = await FramePipeline.LoadAsync(mappedOnly, default))
        using (var frozen = await VersionExport.FreezeAsync(mappedOnly, false))
        {
            var render = frozen.File.Document;
            Assert.DoesNotContain(render.Resources, r => r.Id == origin.Id);
            Assert.DoesNotContain(render.Assets, a => a.Id == original.Id);
            Assert.Contains(render.Assets, a => a.Id == image.Id);
            Assert.Contains(render.Assets, a => a.Id == green.Id);
            Assert.All(mapped.References(), id => Assert.Contains(render.Resources, r => r.Id == id));
            var expected = await Draw(preview, 30);
            Assert.Equal(SKColors.Lime, expected[8 * 40 + 8]);
            var frame = ExportTarget.Frame(Path.Combine(root.FullName, "mapped.png"), 30);
            await VideoExport.RunFrozenAsync(frozen, frame, default, null, false, false, null, null, null, null);
            using var png = SKBitmap.Decode(frame.FullPath);
            Assert.Equal(expected, png.Pixels);
        }
        File.Move(targetPath, Path.Combine(root.FullName, "target.png"));
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => VersionExport.FreezeAsync(file, false));
        Assert.Contains(image.Path, error.Message);
    }

    [Fact]
    public async Task NestedFlippedClipUsesChildTimeAndEffectiveBounds()
    {
        var (source, _, _) = CreateCharacterProject();
        var child = source.Document;
        var nested = new Clip(Guid.NewGuid(), "Nested", ClipKind.Composition, 0, 3)
        {
            CompositionId = child.TimelineId, SourceIn = 1, Transform = new() { Scale = new(-1, 1) }
        };
        var parent = TimelineFiles.Create(child, "Parent") with
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Mirror", TrackKind.Standard) { Clips = [nested] }] }
        };
        using var pipeline = await FramePipeline.LoadAsync(source with { Document = parent }, default);
        var atStart = await Draw(pipeline, 0);
        Assert.Equal(SKColors.Lime, atStart[8 * 40 + 31]);
        Assert.NotEqual(SKColors.Lime, atStart[8 * 40 + 8]);
        Assert.Equal(SKColors.Red, (await Draw(pipeline, 30))[8 * 40 + 31]);
        Assert.Equal(atStart, await Draw(pipeline, 0));
    }

    [Fact]
    public async Task FreeTrianglesAndSwapsSurviveColdSeekExportAndPackageCopy()
    {
        var (file, rig, green) = CreateCharacterProject();
        using var pipeline = await FramePipeline.LoadAsync(file, default);
        var initial = await Draw(pipeline, 0);
        Assert.Equal(SKColors.Red, initial[8 * 40 + 8]);
        Assert.NotEqual(SKColors.Red, initial[8 * 40 + 5]);
        Assert.NotEqual(SKColors.Red, initial[19 * 40 + 19]);
        var later = await Draw(pipeline, 30);
        Assert.Equal(SKColors.Lime, later[8 * 40 + 8]);
        Assert.Equal(initial, await Draw(pipeline, 60));
        Assert.Equal(later, await Draw(pipeline, 30));
        using (var frozen = await VersionExport.FreezeAsync(file, false))
        {
            var target = ExportTarget.Frame(Path.Combine(root.FullName, "render.png"), 30);
            await VideoExport.RunFrozenAsync(frozen, target, default, null, false, false, null, null, null, null);
            using var png = SKBitmap.Decode(target.FullPath);
            Assert.Equal(later, png.Pixels);
        }
        var archive = Path.Combine(root.FullName, "actor.nvpackage");
        var manifest = AssetPackage.Export(file, [file.Document.TimelineId], archive);
        Assert.Contains(manifest.Files, f => f.Id == green.Id);
        var destination = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Target"));
        var review = AssetPackage.Open(archive).Review(destination);
        using var plan = review.Prepare(review.Items.ToDictionary(item => item.Id, _ => AssetImportAction.Copy));
        var result = plan.Commit();
        var moved = ProjectStore.Open(result.Path);
        var imported = TimelineFiles.Activate(moved.Document, plan.ImportedAssets[file.Document.TimelineId]);
        Assert.NotEqual(rig.Id, imported.Sequence.Tracks[0].Clips[0].Rig!.RigId);
        using var restored = await FramePipeline.LoadAsync(moved with { Document = imported }, default);
        Assert.Equal(later, await Draw(restored, 30));
    }

    private static async Task<SKColor[]> Draw(FramePipeline pipeline, int frame)
    {
        var draw = await pipeline.EvaluatePreviewAsync(new(frame, new(30)), default, new());
        using var pixels = new SKBitmap(40, 30);
        using var canvas = new SKCanvas(pixels);
        draw(canvas);
        return pixels.Pixels;
    }

    public void Dispose() => root.Delete(true);
}
