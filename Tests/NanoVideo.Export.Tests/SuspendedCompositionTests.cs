using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;

namespace NanoVideo.Export.Tests;

public sealed class SuspendedCompositionTests
{
    [Fact]
    public void GeneratorBindingsRemainRestorableAfterReplacingSplittingSavingAndCopying()
    {
        var directory = Directory.CreateTempSubdirectory("nv-generator-");
        try
        {
            var picture = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, Path.Combine(directory.FullName, "saved.png"), true);
            var input = Subgraphs.Port(true, "Picture", "Layer", 40, 240);
            var gain = Subgraphs.Port(true, "Gain", "Number", 40, 320);
            var source = EffectGraphs.Create(GraphKind.Generator, "Overlay");
            source = source with { Graph = source.Graph with { Nodes = [.. source.Graph.Nodes, input, gain] } };
            var incompatible = EffectGraphs.Create(GraphKind.Generator, "Empty");
            var key = input.Id.ToString("N");
            var property = gain.Id.ToString("N");
            var old = new EffectInstance(Guid.NewGuid(), source.Id)
            {
                Bindings = new() { [key] = picture.Id },
                Curves = [new(property, [new(0, 1), new(1, 4), new(2, 8)])]
            };
            var host = new Clip(Guid.NewGuid(), "Host", ClipKind.Effect, 0, 2) { Generator = old };
            var main = Timeline("Main", host);
            var effects = new[] { source, incompatible };
            var switched = ClipComponents.ReplaceContent(main.Sequence, host.Id,
                new GeneratorContent { Generator = new(Guid.NewGuid(), incompatible.Id) }, graphs: effects);
            var project = new ProjectDocument("Generator", 128, 72, new(30))
            {
                TimelineId = main.Id, TimelineName = main.Name, Timelines = [main], Assets = [picture],
                Graphs = effects, Sequence = TimelineEdit.Split(switched, host.Id, 1)
            };
            var opened = ProjectStore.Open(ProjectCreationService.Create(directory.FullName, project).Path).Document;
            Assert.True(ProjectReferences.UsesGraph(opened, source.Id));
            Assert.True(ProjectReferences.UsesAsset(opened, picture.Id));
            Assert.DoesNotContain(ProjectReferences.Effects(opened.Sequence), effect => effect.GraphId == source.Id);
            var clips = opened.Sequence.Tracks[0].Clips;
            var first = Assert.Single(clips[0].SuspendedGenerators!);
            var tail = Assert.Single(clips[1].SuspendedGenerators!);
            Assert.NotEqual(first.Id, tail.Id);
            Assert.Equal(0, tail.Curves[0].Keys[1].Time);
            var copies = new[] { main.Id, source.Id, picture.Id }.ToDictionary(id => id, _ => Guid.NewGuid());
            var copied = new ProjectSelectionCopy(opened, copies).Timeline(main.Id, "Copy", "Assets/Copy.nvtimeline");
            var duplicate = copied.Sequence.Tracks[0].Clips[1];
            var saved = Assert.Single(duplicate.SuspendedGenerators!);
            Assert.Equal(copies[source.Id], saved.GraphId);
            Assert.Equal(copies[picture.Id], saved.Bindings[key]);
            var restored = ClipComponents.ReplaceContent(copied.Sequence, duplicate.Id, new GeneratorContent { Generator = saved });
            var current = ClipComponents.GetClip(restored, duplicate.Id);
            Assert.Equal(saved.Id, current.Generator!.Id);
            Assert.Equal(copies[picture.Id], current.Generator.Bindings[key]);
            Assert.Null(current.SuspendedGenerators);
            var cleared = ClipComponents.DiscardGenerator(opened.Sequence, clips[0].Id, first.Id);
            cleared = ClipComponents.DiscardGenerator(cleared, clips[1].Id, tail.Id);
            Assert.False(ProjectReferences.UsesGraph(opened with { Sequence = cleared }, source.Id));
            Assert.False(ProjectReferences.UsesAsset(opened with { Sequence = cleared }, picture.Id));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public void SuspendedFontAndDriverKeepTheirOriginalResourcesAndCopyToTheNewScope()
    {
        var controller = new MusicController(Guid.NewGuid(), "Input");
        var font = new ProjectResource(Guid.NewGuid(), "Assets/Title.ttf");
        var title = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 2) { Text = new("Title") };
        var child = Timeline("Child", title);
        child = child with { Sequence = child.Sequence with { Controllers = [controller] } };
        var driver = new PropertyDriver(Guid.NewGuid(), DriverOperation.Add) { ControllerId = controller.Id };
        var host = new Clip(Guid.NewGuid(), "Instance", ClipKind.Composition, 0, 2)
        {
            CompositionId = child.Id,
            PropertyOverrides =
            [
                new(new(new(title.Id, nameof(TextStyle.FontAssetId)))) { FontAssetId = font.Id },
                new(new(new(title.Id, nameof(ClipTransform.Opacity)))) { LocalDrivers = [driver] }
            ]
        };
        var main = Timeline("Main", host);
        var project = new ProjectDocument("Suspended", 128, 72, new(30))
        {
            TimelineId = main.Id, TimelineName = main.Name, Timelines = [main, child], Resources = [font],
            Sequence = ClipComponents.ReplaceContent(main.Sequence, host.Id, null)
        };
        Assert.True(ResourceReferences.IsReferenced(project, font.Id));
        Assert.Empty(ProjectReferences.ControllerBindings(project));
        Assert.Equal(driver, Assert.Single(ProjectReferences.ControllerBindings(TimelineFiles.Select(project, child.Id))));
        var copies = new[] { main.Id, child.Id, font.Id }.ToDictionary(id => id, _ => Guid.NewGuid());
        var assets = new ProjectSelectionCopy(project, copies);
        var rootCopy = assets.Timeline(main.Id, "MainCopy", "Assets/MainCopy.nvtimeline");
        var childCopy = assets.Timeline(child.Id, "ChildCopy", "Assets/ChildCopy.nvtimeline");
        var edits = rootCopy.Sequence.Tracks[0].Clips[0].SuspendedOverrides!.Select(item => item.Edit).ToArray();
        Assert.Equal(copies[font.Id], edits.Single(edit => edit.FontResourceId.HasValue).FontResourceId);
        var copied = Assert.Single(edits.SelectMany(edit => edit.LocalDrivers));
        Assert.NotEqual(driver.Id, copied.Id);
        Assert.Equal(childCopy.Sequence.Controllers[0].Id, copied.ControllerId);
    }

    [Fact]
    public async Task SuspendedBindingsSurviveReopenAndCopyWithoutBecomingPlaybackDependencies()
    {
        var directory = Directory.CreateTempSubdirectory("nv-archived-");
        try
        {
            var original = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, Path.Combine(directory.FullName, "source.png"), true);
            var picture = original with { Id = Guid.NewGuid(), Path = Path.Combine(directory.FullName, "override.png") };
            var text = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 2) { Text = new("Default"), FieldName = "Title" };
            var leaf = Timeline("Leaf", text);
            var nested = new Clip(Guid.NewGuid(), "Nested", ClipKind.Composition, 0, 2) { CompositionId = leaf.Id };
            var image = new Clip(Guid.NewGuid(), "Picture", ClipKind.Image, 2, 2) { AssetId = original.Id, FieldName = "Cover" };
            var child = Timeline("Child", nested, image);
            var address = new CompositionAddress(new(text.Id, nameof(TextLayer.Content)), nested.Id);
            var host = new Clip(Guid.NewGuid(), "Host", ClipKind.Composition, 0, 4)
            {
                CompositionId = child.Id,
                PropertyOverrides = [new(address) { Text = "Instance" }],
                ImageOverrides = new() { [image.Id] = picture.Id }
            };
            var root = Timeline("Main", host);
            var sequence = ClipComponents.ReplaceContent(root.Sequence, host.Id, new ShapeContent { Shape = new() });
            var project = new ProjectDocument("Overrides", 128, 72, new(30))
            {
                Assets = [original, picture], TimelineId = root.Id, TimelineName = root.Name,
                Timelines = [root, child, leaf], Sequence = sequence
            };
            var file = ProjectStore.Open(ProjectCreationService.Create(directory.FullName, project).Path);
            var document = file.Document;
            var saved = ClipComponents.GetClip(document.Sequence, host.Id);
            Assert.Equal(2, saved.SuspendedOverrides!.Length);
            Assert.Contains(saved.SuspendedOverrides, item => item.CompositionId == child.Id && item.Edit.Address == address);
            Assert.True(ProjectReferences.UsesAsset(document, picture.Id));
            Assert.True(ResourceReferences.IsReferenced(document, child.Id));
            Assert.DoesNotContain(picture.Id, ProjectReferences.PlaybackMedia(document, _ => []));
            using (var independent = await FramePipeline.LoadAsync(file, default))
            {
                Assert.Equal(4, independent.Duration);
            }

            var copies = new[] { root.Id, child.Id, leaf.Id, picture.Id }.ToDictionary(id => id, _ => Guid.NewGuid());
            var assets = new ProjectSelectionCopy(document, copies);
            var rootCopy = assets.Timeline(root.Id, "Copy", "Assets/Copy.nvtimeline");
            var childCopy = assets.Timeline(child.Id, "Card", "Assets/Card.nvtimeline");
            var leafCopy = assets.Timeline(leaf.Id, "Title", "Assets/Title.nvtimeline");
            var copied = Assert.Single(rootCopy.Sequence.Tracks[0].Clips);
            var active = ClipComponents.ReplaceContent(rootCopy.Sequence, copied.Id,
                new CompositionContent { CompositionId = childCopy.Id });
            foreach (var item in copied.SuspendedOverrides!)
            {
                Assert.Equal(childCopy.Id, item.CompositionId);
                active = ClipComponents.RestoreOverride(active, copied.Id, item.Edit.Id);
            }
            var changed = ClipComponents.GetClip(active, copied.Id);
            Assert.Equal(copies[picture.Id], changed.ImageOverrides[childCopy.Sequence.Tracks[0].Clips[1].Id]);
            var key = Assert.Single(changed.PropertyOverrides).Address;
            Assert.Equal(leafCopy.Sequence.Tracks[0].Clips[0].Id, key.Target.ObjectId);
            Assert.Equal(childCopy.Sequence.Tracks[0].Clips[0].Id, Assert.Single(key.InstancePath));
            var updated = document with
            {
                Timelines = [.. document.Timelines, rootCopy, childCopy, leafCopy],
                Assets = [.. document.Assets, picture with { Id = copies[picture.Id] }]
            };
            var resolved = CompositionGraph.Resolve(updated, changed);
            Assert.Equal(copies[picture.Id], resolved.Sequence.Tracks[0].Clips[1].AssetId);
            var title = CompositionGraph.Resolve(resolved, resolved.Sequence.Tracks[0].Clips[0]);
            Assert.Equal("Instance", title.Sequence.Tracks[0].Clips[0].Text!.Content);
            Assert.Equal("Default", text.Text!.Content);
        }
        finally
        {
            directory.Delete(true);
        }
    }

    private static TimelineDocument Timeline(string name, params Clip[] clips) =>
        new(Guid.NewGuid(), name, $"Assets/{name}.nvtimeline", 128, 72, new(30))
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Layer", TrackKind.Standard) { Clips = clips }] }
        };
}
