using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests;

public sealed class CompositionResourceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExtractAndDetachPreserveSharedControlsAndInstanceAutomation(bool deep)
    {
        var first = Layer(0, 1);
        var second = Layer(1, 1);
        var sibling = Layer(2, 1);
        var row = Row(first, second, sibling);
        var doc = Document(row);
        var amount = new TimelineVariable(Guid.NewGuid(), "Amount", BlackboardKind.Number, new() { Value = .35 })
        {
            IsPublic = false
        };
        doc = doc with
        {
            Sequence = doc.Sequence with
            {
                Blackboard = new()
                {
                    Variables = [amount],
                    Bindings = row.Clips.Select(c => new TimelineVariableBinding(amount.Id, new(new(c.Id, "Opacity")))).ToArray()
                }
            }
        };
        var extracted = CompositionResources.Extract(doc, [first.Id, second.Id], row.Id, "Overlay");
        var parent = extracted.Document;
        var board = parent.Sequence.Blackboard;
        Assert.Equal(2, board.Bindings.Length);
        Assert.Equal(amount, board.Bound(new(sibling.Id, "Opacity")));
        var instance = parent.Sequence.Tracks[0].Clips[0];
        var control = Assert.Single(TimelineBlackboardEditor.InputFields(parent, instance));
        Assert.Equal(amount.Id, board.Bound(control.Address.Target)?.Id);
        var key = control.Address.Target.Property;
        instance = instance with
        {
            Curves = [new(key, [new(0, .7)])], Drivers = new() { [key] = [new(Guid.NewGuid(), DriverOperation.Add)] }
        };
        parent = parent with
        {
            Sequence = parent.Sequence with
            {
                Tracks = [parent.Sequence.Tracks[0] with { Clips = [instance, sibling] }]
            }
        };
        var detached = CompositionResources.Detach(parent, instance.Id, "Copy", deep: deep).Document;
        var changed = detached.Sequence.Tracks[0].Clips[0];
        var input = Assert.Single(TimelineBlackboardEditor.InputFields(detached, changed));
        Assert.NotEqual(key, input.Address.Target.Property);
        Assert.Equal(.7, Assert.Single(input.Keys).Value);
        Assert.Single(input.Drivers);
        Assert.Equal(amount.Id, detached.Sequence.Blackboard.Bound(input.Address.Target)?.Id);
        var resolved = BlackboardResolver.Apply(detached);
        var child = CompositionGraph.Resolve(resolved, resolved.Sequence.Tracks[0].Clips[0]);
        Assert.All(child.Sequence.Tracks[0].Clips, c => Assert.Equal(.35, c.Transform.Opacity));
    }

    [Fact]
    public void ExtractionPreservesTheParentAndWritesAnEditableRealFileWithInternalTransitions()
    {
        var folder = Directory.CreateTempSubdirectory("nv-extract-");
        try
        {
            var group = new Track(Guid.NewGuid(), "Parent", TrackKind.Group);
            var head = Layer(0, 1);
            var left = Layer(2.5, 3) with { Speed = 2, SourceIn = 1.5, LocalOffset = 1 };
            var right = Layer(5, 2);
            var tail = Layer(8, 1);
            var graph = new GraphAsset(Guid.NewGuid(), "Dissolve", new([], []))
            {
                Kind = GraphKind.Transition, Path = "Assets/Dissolve.nvgraph"
            };
            var split = new Transition(Guid.NewGuid(), left.Id, right.Id, .5, new(Guid.NewGuid(), graph.Id));
            var track = Row(head, left, right, tail) with
            {
                ParentId = group.Id, SyncLock = true, Volume = .8, RenderQueue = 550,
                Transform = new() { Position = new(12, 9) }, Transitions = [split]
            };
            var file = ProjectCreationService.Create(folder.FullName, Document(group, track) with { Graphs = [graph] });
            var selected = new[] { left.Id, right.Id };
            var plan = CompositionResources.Extract(file.Document, selected, track.Id, "Scene");
            plan.CheckNewFiles(file.Path);
            Assert.False(File.Exists(Path.Combine(file.DirectoryPath, plan.CreatedFiles.Single())));
            Assert.Equal(file.Document.TimelineId, plan.Document.TimelineId);
            Assert.Equal(["Assets/Dissolve.nvgraph"], plan.SharedEffects);
            var outer = plan.Document.Sequence.Tracks[1];
            Assert.Equal(track.Id, outer.Id);
            Assert.Equal(track.ParentId, outer.ParentId);
            Assert.Equal(track.RenderQueue, outer.RenderQueue);
            Assert.True(outer.SyncLock);
            Assert.Equal(track.Transform, outer.Transform);
            Assert.Equal([head.Id, plan.ClipId, tail.Id], outer.Clips.Select(c => c.Id));
            Assert.Empty(outer.Transitions);
            var clip = outer.Clips[1];
            Assert.Equal(ClipKind.Composition, clip.Kind);
            Assert.Equal(2.5, clip.Start.TotalSeconds);
            Assert.Equal(4.5, clip.Duration.TotalSeconds);
            Assert.Equal(4.5, clip.SourceDuration);
            var child = CompositionGraph.Resolve(plan.Document, clip);
            Assert.Equal(new VideoRange(2.5, 7), child.Range);
            var inner = Assert.Single(child.Sequence.Tracks);
            Assert.Null(inner.ParentId);
            Assert.NotEqual(track.Id, inner.Id);
            Assert.Equal(selected, inner.Clips.Select(c => c.Id));
            Assert.Equal(2.5, inner.Clips[0].Start.TotalSeconds);
            Assert.Equal(1.5, inner.Clips[0].SourceIn.TotalSeconds);
            Assert.Equal(2, inner.Clips[0].Speed);
            Assert.Equal(1, inner.Clips[0].LocalOffset);
            Assert.Equal(split.Id, inner.Transitions.Single().Id);
            Assert.Equal(split.Effect.Id, inner.Transitions[0].Effect.Id);
            var saved = ProjectStore.Persist(file with { Document = plan.Document });
            Assert.Throws<IOException>(() => plan.CheckNewFiles(saved.Path));
            Assert.True(File.Exists(Path.Combine(saved.DirectoryPath, "Assets", "Scene.nvtimeline")));
            var reopened = ProjectStore.Open(saved.Path);
            Assert.Equal(plan.TimelineId, reopened.Document.Sequence.Tracks[1].Clips[1].CompositionId);
            Assert.Equal(4, file.Document.Sequence.Tracks[1].Clips.Length);
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public void SelectedGroupKeepsNestedAdjustmentAndInterLayerDriversInOneScope()
    {
        var root = new Track(Guid.NewGuid(), "Outer", TrackKind.Group);
        var group = new Track(Guid.NewGuid(), "Title", TrackKind.Group)
        {
            ParentId = root.Id, Transform = new() { Scale = new(1.2, .9) }
        };
        var filter = Row(new Clip(Guid.NewGuid(), "Grade", ClipKind.Adjustment, 2, 4)) with { ParentId = group.Id };
        var source = Layer(2, 4);
        var linked = Layer(2, 4) with
        {
            Drivers = new() { ["Opacity"] = [new(Guid.NewGuid(), DriverOperation.Add) { Source = new(source.Id, "Opacity") }] }
        };
        var foreground = Row(linked) with { ParentId = group.Id };
        var background = Row(source) with { ParentId = group.Id };
        var document = Document(root, group, filter, foreground, background);
        var plan = CompositionResources.Extract(document, [], group.Id, "Card");
        Assert.Equal([root.Id, plan.TrackId], plan.Document.Sequence.Tracks.Select(t => t.Id));
        Assert.Equal(root.Id, plan.Document.Sequence.Tracks[1].ParentId);
        var child = TimelineFiles.Select(plan.Document, plan.TimelineId);
        Assert.Equal([group.Id, filter.Id, foreground.Id, background.Id], child.Sequence.Tracks.Select(t => t.Id));
        Assert.Null(child.Sequence.Tracks[0].ParentId);
        Assert.Equal(group.Id, child.Sequence.Tracks[1].ParentId);
        Assert.Equal(group.Transform, child.Sequence.Tracks[0].Transform);
        Assert.Equal(source.Id, child.Sequence.Tracks[2].Clips[0].Drivers["Opacity"][0].Source!.Value.ObjectId);
        Assert.NotSame(linked.Drivers["Opacity"], child.Sequence.Tracks[2].Clips[0].Drivers["Opacity"]);
        Assert.Throws<InvalidOperationException>(() => CompositionResources.Extract(document, [filter.Clips[0].Id], filter.Id, "Partial"));
        Assert.Throws<InvalidOperationException>(() => CompositionResources.Extract(document, [linked.Id], foreground.Id, "Partial"));
        Assert.Throws<InvalidOperationException>(() => CompositionResources.Extract(document, [source.Id], background.Id, "Partial"));
    }

    [Fact]
    public void SingleClipAudioKeepsMediaTimeAndVolumeAfterNestedMixing()
    {
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Audio, "Assets/Vocal.wav");
        var audio = new Clip(Guid.NewGuid(), "Vocal", ClipKind.Audio, 4.25, 3.5)
        {
            AssetId = asset.Id, Volume = .8, Speed = 1.5, SourceIn = 2.2,
            LocalOffset = .75, FadeIn = .8, FadeOut = .3,
            Curves = [new("Volume", [new(0, .5), new(3.5, 1)])]
        };
        var track = Row(audio) with { Volume = .5 };
        var original = Document(track) with { Assets = [asset] };
        var plan = CompositionResources.Extract(original, [audio.Id], track.Id, "Voice");
        Assert.Equal(["Vocal.wav"], plan.SharedMedia);
        var mixed = CompositionGraph.MixDocument(plan.Document);
        var voice = Assert.Single(mixed.Sequence.AudibleTracks());
        var clip = Assert.Single(voice.Clips);
        Assert.Equal(audio.Start, clip.Start);
        Assert.Equal(audio.End, clip.End);
        Assert.Equal(audio.Speed, clip.Speed);
        Assert.Equal(audio.SourceIn, clip.SourceIn);
        Assert.Equal(audio.LocalOffset, clip.LocalOffset);
        Assert.Equal(audio.FadeIn, clip.FadeIn);
        Assert.Equal(audio.FadeOut, clip.FadeOut);
        Assert.Equal(audio.Curves[0].Keys, clip.Curves[0].Keys);
        Assert.Equal(.5, mixed.Sequence.Hierarchy(voice).Aggregate(1d, (value, t) => value * t.Volume));
    }

    [Fact]
    public void RejectsCutTransitionsLockedAncestorsHolesAndSplitLinksWithoutEditing()
    {
        var a = Layer(0, 2);
        var b = Layer(1.5, 2);
        var left = Row(a, b) with
        {
            Transitions = [new(Guid.NewGuid(), a.Id, b.Id, .5, new(Guid.NewGuid(), Guid.Empty))]
        };
        Assert.Throws<InvalidOperationException>(() => CompositionResources.Extract(Document(left), [b.Id], left.Id, "Cut"));
        var parent = new Track(Guid.NewGuid(), "Locked", TrackKind.Group) { Locked = true };
        Assert.Throws<InvalidOperationException>(() => CompositionResources.Extract(
            Document(parent, left with { ParentId = parent.Id }), [a.Id, b.Id], left.Id, "Locked"));
        var c = Layer(4, 2);
        var gap = Row(a, Layer(2, 2), c);
        Assert.Throws<InvalidOperationException>(() => CompositionResources.Extract(Document(gap), [a.Id, c.Id], gap.Id, "Gap"));
        var other = Row(c);
        Assert.Throws<InvalidOperationException>(() => CompositionResources.Extract(
            Document(Row(a), Row(Layer(0, 2)), other), [a.Id, c.Id], null, "Crossing"));
        var link = Guid.NewGuid();
        var linked = Row(a with { StyleLink = link }, c with { StyleLink = link });
        Assert.Throws<InvalidOperationException>(() => CompositionResources.Extract(Document(linked), [a.Id], linked.Id, "Linked"));
        var exposed = Row(a with { FieldName = "Title" });
        Assert.Throws<InvalidOperationException>(() => CompositionResources.Extract(Document(exposed), [a.Id], exposed.Id, "Published"));
        Assert.Equal(2, left.Clips.Length);
        Assert.Single(left.Transitions);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DetachRetargetsOnlyThisInstanceAndItsInternalEdits(bool deep)
    {
        var graph = new GraphAsset(Guid.NewGuid(), "Blur", new([], [])) { Path = "Assets/Blur.nvgraph" };
        var driver = new PropertyDriver(Guid.NewGuid(), DriverOperation.Add) { Value = .5 };
        var layer = Layer(0, 6) with
        {
            FieldName = "Title", Effects = [new(Guid.NewGuid(), graph.Id)],
            Drivers = new() { ["Opacity"] = [driver] }
        };
        var source = new TimelineDocument(Guid.NewGuid(), "Title", "Assets/Title.nvtimeline", 640, 360, new(30))
        {
            Sequence = new() { Tracks = [Row(layer)] }
        };
        var edit = new CompositionOverride(new(new(layer.Id, "Opacity")))
        {
            Value = .25, EditedDrivers = [driver with { Value = .05 }]
        };
        var outerEffect = new EffectInstance(Guid.NewGuid(), graph.Id);
        var first = new Clip(Guid.NewGuid(), "Card", ClipKind.Composition, 2, 2)
        {
            CompositionId = source.Id, SourceIn = .75, Speed = 1.25,
            TextOverrides = new() { [layer.Id] = "Live" }, PropertyOverrides = [edit], Effects = [outerEffect]
        };
        var second = first with { Id = Guid.NewGuid(), Start = 6, Effects = [] };
        var parent = Document(Row(first, second));
        var project = parent with { Timelines = [.. parent.Timelines, source], Graphs = [graph] };
        var plan = CompositionResources.Detach(project, first.Id, "Copy", "Assets/Cards", deep);
        Assert.Equal("Assets/Cards/Copy.nvtimeline", plan.CreatedFiles[0]);
        Assert.Equal(deep ? 2 : 1, plan.CreatedFiles.Length);
        Assert.Equal(!deep, plan.SharedEffects.Contains(graph.Path));
        var changed = plan.Document.Sequence.Tracks[0].Clips[0];
        Assert.Equal(first.Id, changed.Id);
        Assert.Equal(outerEffect.Id, changed.Effects[0].Id);
        Assert.Equal(graph.Id, changed.Effects[0].GraphId);
        Assert.Equal(first.Start, changed.Start);
        Assert.Equal(first.SourceIn, changed.SourceIn);
        Assert.Equal(first.Speed, changed.Speed);
        Assert.Same(second, plan.Document.Sequence.Tracks[0].Clips[1]);
        Assert.NotEqual(second.CompositionId, changed.CompositionId);
        var copy = CompositionGraph.Resolve(plan.Document, changed);
        var copied = copy.Sequence.Tracks[0].Clips[0];
        Assert.NotEqual(layer.Id, copied.Id);
        Assert.Equal("Live", copied.Text!.Content);
        Assert.Equal(copied.Id, Assert.Single(changed.TextOverrides).Key);
        Assert.Equal(copied.Id, changed.PropertyOverrides[0].Address.Target.ObjectId);
        Assert.Equal(edit.Id, changed.PropertyOverrides[0].Id);
        Assert.Equal(.25, copied.Transform.Opacity);
        Assert.Equal(.05, copied.Drivers["Opacity"][0].Value.X);
        Assert.Equal(copied.Drivers["Opacity"][0].Id, changed.PropertyOverrides[0].EditedDrivers[0].Id);
        Assert.Equal(deep, copied.Effects[0].GraphId != graph.Id);
        Assert.Equal(source.Id, project.Sequence.Tracks[0].Clips[0].CompositionId);
    }

    private static Clip Layer(double start, double duration) =>
        new(Guid.NewGuid(), "Title", ClipKind.Text, start, duration) { Text = new("Title") };

    private static Track Row(params Clip[] clips) => new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = clips };

    private static ProjectDocument Document(params Track[] tracks)
    {
        var timeline = new TimelineDocument(Guid.NewGuid(), "Programme", "Assets/Programme.nvtimeline", 640, 360, new(30))
        {
            Sequence = new() { Tracks = tracks }
        };
        return new(timeline.Name, timeline.Width, timeline.Height, timeline.FrameRate)
        {
            TimelineId = timeline.Id, TimelineName = timeline.Name, Timelines = [timeline], Sequence = timeline.Sequence
        };
    }
}
