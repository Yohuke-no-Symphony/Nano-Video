using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Vfx;

namespace NanoVideo.Application.Tests;

public sealed class ComponentTemplateTests
{
    [Theory]
    [InlineData(ClipKind.Empty)]
    [InlineData(ClipKind.Audio)]
    [InlineData(ClipKind.Midi)]
    public void TemplateImportsKeepParticlesAndRemapTheirActiveAndSuspendedBindings(ClipKind kind)
    {
        var root = Directory.CreateTempSubdirectory("nv-visual-");
        try
        {
            var catalog = new LibraryCatalog(root.FullName, Path.Combine(root.FullName, "bundled"));
            var notes = kind == ClipKind.Midi;
            var source = new ProjectAsset(Guid.NewGuid(), notes ? AssetKind.Midi : AssetKind.Audio,
                Path.Combine(root.FullName, notes ? "notes.nvasset" : "sound.wav"));
            File.WriteAllText(source.Path, notes ?
                """{"TypeId":"NanoVideo.EventScore","Data":{"DurationSeconds":1,"TrackNames":["Events"],"Notes":[],"BarCount":1}}""" : "fixture");
            var visual = ComponentCatalog.Get(EffectRole.VisualEffect).Create(Guid.NewGuid(), BuiltinVfxGraphs.Definitions[0].Id);
            var generator = new GraphAsset(Guid.NewGuid(), "Earlier", new([], [])) { Kind = GraphKind.Generator };
            var previous = new TimelineDocument(Guid.NewGuid(), "Earlier", "Assets/Earlier.nvtimeline", 128, 72, new(30));
            var clip = new Clip(Guid.NewGuid(), "Particles", kind, 0, 2)
            {
                AssetId = kind == ClipKind.Empty ? null : source.Id,
                SourceDuration = kind == ClipKind.Empty ? null : 1,
                ExtendSource = kind != ClipKind.Empty,
                Effects = [visual],
                SuspendedGenerators =
                [
                    new(Guid.NewGuid(), generator.Id) { Bindings = new() { ["Sound"] = source.Id } }
                ],
                SuspendedOverrides =
                [
                    new(previous.Id, new(new(new(Guid.NewGuid(), nameof(Clip.AssetId)))) { AssetId = source.Id })
                ]
            };
            var main = new TimelineDocument(Guid.NewGuid(), "Main", "Assets/Main.nvtimeline", 128, 72, new(30))
            {
                Sequence = new() { Tracks = [new(Guid.NewGuid(), "Visual", TrackKind.Standard) { Clips = [clip] }] }
            };
            var project = new ProjectDocument("Composition", 128, 72, new(30))
            {
                Assets = [source], Graphs = [generator], TimelineId = main.Id, TimelineName = main.Name,
                Timelines = [main, previous], Sequence = main.Sequence
            };
            var file = FixtureMedia.Create(root.FullName, project);
            var template = catalog.SaveTemplate("Complete", file);
            var full = catalog.OpenTemplate(template).Document.Sequence.Tracks[0].Clips[0];
            Assert.Single(full.SuspendedOverrides!);
            Assert.Single(full.SuspendedGenerators!);
            var target = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Target"));
            var created = catalog.OpenTimelineTemplate(template).CreateTimeline(target);
            var opened = ProjectStore.Open(created.Path).Document;
            var imported = Assert.Single(opened.Sequence.Tracks[0].Clips);
            Assert.True(imported.HasPicture);
            Assert.Equal(kind == ClipKind.Audio, imported.HasSound);
            Assert.Equal(kind, imported.Kind);
            Assert.Equal(clip.ExtendSource, imported.ExtendSource);
            var asset = Assert.Single(opened.Assets);
            Assert.NotEqual(source.Id, asset.Id);
            Assert.Equal(kind == ClipKind.Empty ? null : asset.Id, imported.AssetId);
            var suspended = Assert.Single(imported.SuspendedGenerators!);
            var graph = Assert.Single(opened.Graphs);
            Assert.NotEqual(generator.Id, graph.Id);
            Assert.Equal(graph.Id, suspended.GraphId);
            Assert.Equal(asset.Id, suspended.Bindings["Sound"]);
            var edit = Assert.Single(imported.SuspendedOverrides!);
            Assert.Equal(asset.Id, edit.Edit.AssetId);
            Assert.Equal(opened.Timelines.Single(item => item.Name == previous.Name).Id, edit.CompositionId);
            var effect = Assert.Single(imported.Effects);
            Assert.Equal(visual.GraphId, effect.GraphId);
            Assert.NotEqual(visual.Id, effect.Id);
            Assert.DoesNotContain(opened.Timelines, item => item.Id == previous.Id);

            var node = new VisualNode(Guid.NewGuid(), "Number", "Rate", 20, 30);
            var group = catalog.SaveGroup("Selected", file, new([node], []), new HashSet<Guid> { node.Id });
            var inserted = catalog.InsertGroup(group, null, new([], []));
            Assert.Empty(inserted.Assets);
            Assert.Empty(inserted.Graphs);
            Assert.Equal("Rate", Assert.Single(inserted.Graph!.Nodes).Label);
        }
        finally
        {
            root.Delete(true);
        }
    }
}
