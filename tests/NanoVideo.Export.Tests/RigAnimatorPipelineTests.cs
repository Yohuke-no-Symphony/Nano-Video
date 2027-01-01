using System.Text.Json;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Export.Worker;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class RigAnimatorPipelineTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-controller-");
    private readonly Guid original = Guid.NewGuid();
    private readonly Guid target = Guid.NewGuid();
    private readonly Guid controller = Guid.NewGuid();
    private readonly Guid[] actions = [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()];

    private ProjectFile Create()
    {
        var folder = root.CreateSubdirectory("Source/Assets");
        ProjectAsset Image(string name, SKColor color)
        {
            using var bitmap = new SKBitmap(8, 8);
            bitmap.Erase(color);
            using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(Path.Combine(folder.FullName, name), png.ToArray());
            return new(Guid.NewGuid(), AssetKind.Image, "Assets/" + name);
        }

        var red = Image("original.png", SKColors.Red);
        var blue = Image("target.png", SKColors.Blue);
        var green = Image("swap.png", SKColors.Lime);
        RigAsset Rig(Guid id, ProjectAsset image)
        {
            var bone = new RigBone(Guid.NewGuid(), "Arm", new(4, 4), 10);
            var mesh = RigMesh.Grid(bone.Id, new(4, 4), new(16, 16));
            var slot = new RigSlot(Guid.NewGuid(), "Sleeve", image.Id, mesh) { Alternatives = [green.Id] };
            return new(id, 48, 32) { Bones = [bone], Slots = [slot] };
        }

        var source = Rig(original, red);
        var destination = Rig(target, blue);
        var swap = RigChannels.Image(source.Slots[0].Id);
        var position = RigChannels.Position(source.Bones[0].Id);
        var first = new RigAnimation(actions[0], original, 2, [new(swap, [new(0, 0)])]);
        var second = new RigAnimation(actions[1], original, 2, [new(swap, [new(0, 1)])]);
        var offset = new RigAnimation(actions[2], original, 2, [new(position, [new(0, new Vector2(8, 0))])]);
        var muted = new RigAnimation(actions[3], original, 2, [new(position, [new(0, new Vector2(30, 0))])]);
        var a = new RigState(Guid.NewGuid(), "A", first.Id);
        var b = new RigState(Guid.NewGuid(), "B", second.Id);
        var c = new RigState(Guid.NewGuid(), "C", offset.Id);
        var d = new RigState(Guid.NewGuid(), "D", muted.Id);
        var animator = new RigAnimator(controller, original, 2,
        [
            new(Guid.NewGuid(), "Color", a.Id, [a, b], [new(a.Id, b.Id, 1)]),
            new(Guid.NewGuid(), "Add", c.Id, [c], []) { Weight = .5, Additive = true },
            new(Guid.NewGuid(), "Muted", d.Id, [d], []) { Muted = true }
        ]);
        var instance = new RigInstance(target)
        {
            AnimationId = controller,
            Loop = true,
            Mapping = new()
            {
                [source.Bones[0].Id] = destination.Bones[0].Id,
                [source.Slots[0].Id] = destination.Slots[0].Id
            }
        };
        var clip = new Clip(Guid.NewGuid(), "Character", ClipKind.Rig, 0, 4) { Rig = instance };
        var document = new ProjectDocument("Motion", 48, 32, new(30))
        {
            Assets = [red, blue, green],
            Resources =
            [
                new(original, "Assets/original.nvrig", JsonSerializer.Serialize(source)),
                new(target, "Assets/target.nvrig", JsonSerializer.Serialize(destination)),
                new(first.Id, "Assets/first.nvanim", JsonSerializer.Serialize(first)),
                new(second.Id, "Assets/second.nvanim", RigResources.Write(second)),
                new(offset.Id, "Assets/offset.nvanim", RigResources.Write(offset)),
                new(muted.Id, "Assets/muted.nvanim", RigResources.Write(muted)),
                new(controller, "Assets/layers.nvcontroller", RigResources.Write(animator))
            ],
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] }] }
        };
        var file = ProjectStore.Persist(new(Path.Combine(folder.Parent!.FullName, "motion.nvproj"), document));
        return ProjectStore.Open(file.Path);
    }

    [Fact]
    public async Task RetargetedControllerKeepsEveryLayerInVersionsAndCopiesWhileExportSkipsOriginalArtwork()
    {
        var file = Create();
        var sourceImage = file.Document.Assets.Single(asset => asset.Path == "Assets/original.png");
        using var live = await FramePipeline.LoadAsync(file, default);
        var later = await Draw(live, 30);
        var first = await Draw(live, 0);
        Assert.Equal(SKColors.Blue, first[10 * 48 + 10]);
        Assert.NotEqual(SKColors.Blue, first[10 * 48 + 5]);
        Assert.Equal(SKColors.Lime, later[10 * 48 + 10]);
        Assert.Equal(first, await Draw(live, 60));
        Assert.Equal(later, await Draw(live, 30));

        var versions = new ProjectVersions(file);
        var saved = await versions.SaveAsync("Layers");
        var path = Path.Combine(root.FullName, "layers.nvpackage");
        var manifest = AssetPackage.Export(file, [file.Document.TimelineId], path);
        Assert.Contains(manifest.Files, item => item.Id == sourceImage.Id);
        Assert.All(actions, id => Assert.Contains(manifest.Files, item => item.Id == id));
        var other = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Copy"));
        var review = AssetPackage.Open(path).Review(other);
        using var plan = review.Prepare(review.Items.ToDictionary(item => item.Id, _ => AssetImportAction.Copy));
        var opened = ProjectStore.Open(plan.Commit().Path);
        var copy = TimelineFiles.Activate(opened.Document, plan.ImportedAssets[file.Document.TimelineId]);
        var rig = copy.Sequence.Tracks.Single().Clips.Single().Rig!;
        Assert.Equal(plan.ImportedAssets[target], rig.RigId);
        Assert.Equal(plan.ImportedAssets[controller], rig.AnimationId);
        var remapped = RigResources.Get<RigAnimator>(copy, rig.AnimationId!.Value);
        Assert.Equal(plan.ImportedAssets[original], remapped.RigId);
        Assert.Equal(actions.Select(id => plan.ImportedAssets[id]),
            remapped.Layers.SelectMany(layer => layer.States).Select(state => state.AnimationId));
        using var transferred = await FramePipeline.LoadAsync(opened with { Document = copy }, default);
        Assert.Equal(later, await Draw(transferred, 30));

        File.Move(Path.Combine(file.DirectoryPath, sourceImage.Path), Path.Combine(root.FullName, "removed.png"));
        await Assert.ThrowsAsync<InvalidDataException>(() => versions.FreezeAsync());
        using var restored = await versions.OpenAsync(saved.Id);
        Assert.Contains(restored.File.Document.Resources, item => item.Id == original);
        Assert.Contains(restored.File.Document.Assets, item => item.Id == sourceImage.Id);
        using var restoredPipeline = await FramePipeline.LoadAsync(restored.File, default);
        Assert.Equal(first, await Draw(restoredPipeline, 0));

        using var frozen = await VersionExport.FreezeAsync(file, false);
        var render = frozen.File.Document;
        Assert.DoesNotContain(render.Resources, item => item.Id == original);
        Assert.DoesNotContain(render.Assets, item => item.Id == sourceImage.Id);
        Assert.Contains(render.Resources, item => item.Id == target);
        Assert.All(actions.Append(controller), id => Assert.Contains(render.Resources, item => item.Id == id));
        var frame = ExportTarget.Frame(Path.Combine(root.FullName, "actual.png"), 30);
        await VideoExport.RunFrozenAsync(frozen, frame, default, null, false, false, null, null, null, null);
        using var png = SKBitmap.Decode(frame.FullPath);
        Assert.Equal(later, png.Pixels);
    }

    [Fact]
    public async Task MissingFutureStateBlocksOnlyTheActiveController()
    {
        var file = Create();
        var missing = file.Document.Resources.Select(item => item.Id == actions[1] ? item with { Missing = true } : item).ToArray();
        var document = file.Document with { Resources = missing };
        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            VersionExport.FreezeAsync(file with { Document = document }, false));
        Assert.Contains("second.nvanim", error.Message);
        var track = document.Sequence.Tracks.Single();
        var clip = track.Clips.Single() with { ContentDisabled = true };
        var disabled = document.Sequence with { Tracks = [track with { Clips = [clip] }] };
        using var frozen = await VersionExport.FreezeAsync(file with { Document = document with { Sequence = disabled } }, false);
        Assert.DoesNotContain(frozen.File.Document.Resources, item => item.Id == controller);
    }

    private static async Task<SKColor[]> Draw(FramePipeline pipeline, int index)
    {
        var draw = await pipeline.EvaluatePreviewAsync(new(index, new(30)), default, new());
        using var bitmap = new SKBitmap(48, 32);
        using var canvas = new SKCanvas(bitmap);
        draw(canvas);
        return bitmap.Pixels;
    }

    public void Dispose() => root.Delete(true);
}
