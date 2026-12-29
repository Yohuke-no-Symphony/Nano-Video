using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests;

public sealed class CompositionVariantTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-variant-");

    [Fact]
    public async Task ReopenAndUpdateKeepRealLocalIdentitiesAndIndependentChanges()
    {
        var file = await Create();
        var current = file.Document;
        var local = Current(current);
        var source = Source(current);
        var layer = local.Sequence.Tracks[0].Clips[0];
        Assert.NotEqual(source.Sequence.Tracks[0].Clips[0].Id, layer.Id);
        Assert.Equal(layer.Id, local.Variant!.ObjectIds[source.Sequence.Tracks[0].Clips[0].Id]);
        var before = await CompositionVariants.CheckAsync(file, local.Id);
        Assert.False(before.HasChanges);
        Assert.NotNull(before.ValidVersion);
        var custom = ReplaceLayer(local, clip => clip with { Text = clip.Text! with { Content = "Title B" } });
        var edited = ReplaceLayer(source, clip => clip with
        {
            Name = "New title", Text = clip.Text! with { Bold = true }, Transform = new() { Position = new(40, 80) }
        });
        var applied = Changed(file, edited, custom);
        var update = await CompositionVariants.CheckAsync(applied, local.Id);
        Assert.True(update.CanApply);
        Assert.NotEmpty(update.Changes);
        Assert.All(update.Changes, change => Assert.True(change.Automatic));
        var candidate = update.Preview.Sequence.Tracks[0].Clips[0];
        Assert.Equal(layer.Id, candidate.Id);
        Assert.Equal("Title B", candidate.Text!.Content);
        Assert.True(candidate.Text.Bold);
        Assert.Equal(new Vector2(40, 80), candidate.Transform.Position);
        Assert.False(applied.Document.Sequence.Tracks[0].Clips[0].Text!.Bold);
        var accepted = await CompositionVariants.ApplyAsync(applied, update);
        var persisted = ProjectStore.Persist(applied with { Document = accepted });
        var reopened = ProjectStore.Open(persisted.Path);
        Assert.Equal(layer.Id, reopened.Document.Sequence.Tracks[0].Clips[0].Id);
        Assert.False((await CompositionVariants.CheckAsync(reopened, local.Id)).HasChanges);
        var independent = TimelineFiles.Create(reopened.Document, "Independent", local.Id);
        Assert.Null(Current(independent).Variant);
        Assert.Equal("Original", Source(reopened.Document).Sequence.Tracks[0].Clips[0].Text!.Content);
    }

    [Fact]
    public async Task TenUsesShareOneConflictAndOnlyAResolvedCurrentCandidateCanApply()
    {
        var file = await Create();
        var variant = Current(file.Document);
        var source = Source(file.Document);
        var local = ReplaceLayer(variant, c => c with { Text = c.Text! with { Content = "Here" } });
        var changed = ReplaceLayer(source, c => c with { Text = c.Text! with { Content = "Source", Italic = true } });
        file = Changed(file, changed, local);
        var document = file.Document;
        for (var i = 0; i < 10; i++)
        {
            var clip = new Clip(Guid.NewGuid(), "Title", ClipKind.Composition, 0, 2) { CompositionId = variant.Id };
            document = TimelineFiles.Create(document, $"Song {i}") with
            {
                Sequence = new() { Tracks = [new(Guid.NewGuid(), "Card", TrackKind.Standard) { Clips = [clip] }] }
            };
        }
        file = file with { Document = document };
        var update = await CompositionVariants.CheckAsync(file, variant.Id);
        Assert.Equal(10, update.AffectedTimelineIds.Length);
        Assert.False(update.CanApply);
        var conflict = Assert.Single(update.Conflicts);
        Assert.Equal(VariantConflictKind.Field, conflict.Kind);
        Assert.Equal(local.Sequence.Tracks[0].Clips[0].Id, conflict.ObjectId);
        await Assert.ThrowsAsync<InvalidOperationException>(() => CompositionVariants.ApplyAsync(file, update));
        var accepted = Choose(update, conflict, VariantChoice.Local);
        Assert.True(accepted.CanApply);
        var result = await CompositionVariants.ApplyAsync(file, accepted);
        Assert.Equal(document.TimelineId, result.TimelineId);
        Assert.All(update.AffectedTimelineIds, song =>
        {
            var consumer = TimelineFiles.Select(result, song);
            var resolved = CompositionGraph.Resolve(consumer, consumer.Sequence.Tracks[0].Clips[0]);
            Assert.Equal("Here", resolved.Sequence.Tracks[0].Clips[0].Text!.Content);
            Assert.True(resolved.Sequence.Tracks[0].Clips[0].Text!.Italic);
        });
        var changedAgain = ReplaceLayer(changed, c => c with { Name = "Newer" });
        await Assert.ThrowsAsync<InvalidOperationException>(() => CompositionVariants.ApplyAsync(Changed(file, changedAgain), accepted));
        var next = Choose(update, conflict, VariantChoice.Source);
        Assert.Equal("Source", next.Candidate.Sequence.Tracks[0].Clips[0].Text!.Content);
    }

    [Fact]
    public async Task DeletedObjectCanBeBoundToAnExplicitReplacementWithoutMatchingItsName()
    {
        var file = await Create();
        var source = Source(file.Document);
        var local = ReplaceLayer(Current(file.Document), c => c with { Text = c.Text! with { Italic = true } });
        var old = local.Sequence.Tracks[0].Clips[0];
        var changed = ReplaceLayer(source, c => c with { Id = Guid.NewGuid(), Text = new("Different") });
        file = Changed(file, changed, local);
        var update = await CompositionVariants.CheckAsync(file, local.Id);
        var conflict = Assert.Single(update.Conflicts, c => c.Kind == VariantConflictKind.Removed);
        var target = Assert.Single(conflict.Targets);
        var rebound = Choose(update, conflict, VariantChoice.Rebind, target);
        Assert.Empty(rebound.Conflicts);
        var result = await CompositionVariants.ApplyAsync(file, rebound);
        var layer = Assert.Single(result.Sequence.Tracks[0].Clips);
        Assert.Equal(old.Id, layer.Id);
        Assert.True(layer.Text!.Italic);
        Assert.Equal("Different", layer.Text.Content);
        Assert.Equal(old.Id, Current(result).Variant!.ObjectIds[changed.Sequence.Tracks[0].Clips[0].Id]);
        var next = await CompositionVariants.CheckAsync(file with { Document = result }, local.Id);
        Assert.False(next.HasChanges);
    }

    [Fact]
    public async Task UnmatchedEditSurvivesReopenAndOnlyItsChangedFieldsMoveToTheChosenObject()
    {
        var file = await Create();
        var source = Source(file.Document);
        var local = ReplaceLayer(Current(file.Document), c => c with { Text = c.Text! with { Italic = true } });
        var replacement = ReplaceLayer(source, c => c with { Id = Guid.NewGuid(), Name = "Replacement", Text = new("New") });
        file = Changed(file, replacement, local);
        var update = await CompositionVariants.CheckAsync(file, local.Id);
        var decision = Choose(update, Assert.Single(update.Conflicts), VariantChoice.Source);
        var accepted = await CompositionVariants.ApplyAsync(file, decision);
        var saved = ProjectStore.Persist(file with { Document = accepted });
        var reopened = ProjectStore.Open(saved.Path);
        var retained = Assert.Single(Current(reopened.Document).Variant!.Unmatched);
        Assert.Equal(local.Variant!.BaseVersion, retained.BaseVersion);
        new ProjectVersions(reopened).Collect();
        _ = await new ProjectVersions(reopened).ReadAsync(retained.BaseVersion);
        var target = reopened.Document.Sequence.Tracks[0].Clips[0];
        Assert.Throws<InvalidDataException>(() => CompositionVariants.Recover(reopened.Document, local.Id, retained.Id, Guid.NewGuid()));
        Assert.Throws<InvalidDataException>(() => CompositionVariants.Recover(reopened.Document, local.Id, retained.Id));
        var result = CompositionVariants.Recover(reopened.Document, local.Id, retained.Id, target.Id);
        var restored = Assert.Single(result.Sequence.Tracks[0].Clips);
        Assert.Equal(target.Id, restored.Id);
        Assert.Equal("Replacement", restored.Name);
        Assert.Equal("New", restored.Text!.Content);
        Assert.True(restored.Text.Italic);
        Assert.Empty(Current(result).Variant!.Unmatched);
        Assert.False(target.Text!.Italic);
    }

    [Fact]
    public async Task RemovingAWholeTrackCannotSilentlyDropAnInstanceBinding()
    {
        var file = await Create();
        var local = Current(file.Document);
        var track = local.Sequence.Tracks[0];
        var source = Source(file.Document) with { Sequence = new() };
        file = Changed(file, source);
        var clip = new Clip(Guid.NewGuid(), "Title", ClipKind.Composition, 0, 2)
        {
            CompositionId = local.Id, TextOverrides = new() { [track.Clips[0].Id] = "Here" }
        };
        var consumer = TimelineFiles.Create(file.Document, "Final") with
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Card", TrackKind.Standard) { Clips = [clip] }] }
        };
        file = file with { Document = consumer };
        var update = await CompositionVariants.CheckAsync(file, local.Id);
        var conflict = Assert.Single(update.Conflicts);
        Assert.Equal(VariantConflictKind.Removed, conflict.Kind);
        Assert.Equal(track.Id, conflict.ObjectId);
        var accepted = await CompositionVariants.ApplyAsync(file, Choose(update, conflict, VariantChoice.Local));
        Assert.Equal(track.Id, accepted.Timelines.Single(t => t.Id == local.Id).Sequence.Tracks[0].Id);
        Assert.Equal("Here", CompositionGraph.Resolve(accepted, clip).Sequence.Tracks[0].Clips[0].Text!.Content);
    }

    [Fact]
    public async Task DeletedAnchorCanBeReplacedOrAnUnmatchedLayerRecoveredLater()
    {
        var file = await Create(adjustment: true);
        var local = Current(file.Document);
        var source = Source(file.Document);
        var first = local.Sequence.Tracks[0];
        var last = local.Sequence.Tracks[1];
        var added = new Track(Guid.NewGuid(), "Brand", TrackKind.Standard);
        local = local with { Sequence = local.Sequence with { Tracks = [first, added, last] } };
        source = source with { Sequence = source.Sequence with { Tracks = [source.Sequence.Tracks[1]] } };
        file = Changed(file, source, local);
        var update = await CompositionVariants.CheckAsync(file, local.Id);
        var conflict = Assert.Single(update.Conflicts);
        Assert.Equal(VariantConflictKind.Anchor, conflict.Kind);
        var revised = Choose(update, conflict, VariantChoice.PlaceBefore, last.Id);
        Assert.Equal([added.Id, last.Id], revised.Preview.Sequence.Tracks.Select(t => t.Id));
        var accepted = await CompositionVariants.ApplyAsync(file, Choose(update, conflict, VariantChoice.Source));
        var edit = Assert.Single(Current(accepted).Variant!.Unmatched);
        var restored = CompositionVariants.Recover(accepted, local.Id, edit.Id);
        Assert.Equal([last.Id, added.Id], restored.Sequence.Tracks.Select(t => t.Id));
        Assert.Empty(Current(restored).Variant!.Unmatched);
    }

    [Fact]
    public async Task MissingSourceCannotBeResolvedUsingUnrelatedData()
    {
        var file = await Create();
        var variant = Current(file.Document);
        file = file with { Document = file.Document with { Timelines = [variant] } };
        var update = await CompositionVariants.CheckAsync(file, variant.Id);
        var conflict = Assert.Single(update.Conflicts);
        Assert.Equal(VariantConflictKind.MissingSource, conflict.Kind);
        Assert.NotNull(update.ValidVersion);
        Assert.Throws<InvalidOperationException>(() => Choose(update, conflict, VariantChoice.Source));
        await Assert.ThrowsAsync<InvalidOperationException>(() => CompositionVariants.ApplyAsync(file, update));
    }

    [Fact]
    public async Task LocalInsertionRequiresExplicitPlacementAfterAnAdjustmentOrQueueChange()
    {
        var file = await Create(adjustment: true);
        var local = Current(file.Document);
        var source = Source(file.Document);
        var first = local.Sequence.Tracks[0];
        var last = local.Sequence.Tracks[1];
        var added = new Track(Guid.NewGuid(), "Brand", TrackKind.Standard)
        {
            Clips = [new(Guid.NewGuid(), "Shape", ClipKind.Shape, 0, 2) { Shape = new() }]
        };
        local = local with { Sequence = local.Sequence with { Tracks = [first, added, last] } };
        var adjusted = source.Sequence.Tracks[0] with { RenderQueue = 1000 };
        source = source with { Sequence = source.Sequence with { Tracks = [adjusted, source.Sequence.Tracks[1]] } };
        file = Changed(file, source, local);
        var update = await CompositionVariants.CheckAsync(file, local.Id);
        var conflict = Assert.Single(update.Conflicts);
        Assert.Equal(VariantConflictKind.RenderScope, conflict.Kind);
        Assert.Contains(last.Id, conflict.Targets);
        var revised = Choose(update, conflict, VariantChoice.PlaceAfter, last.Id);
        Assert.Empty(revised.Conflicts);
        Assert.Equal([first.Id, last.Id, added.Id], revised.Preview.Sequence.Tracks.Select(t => t.Id));
        Assert.Equal(1000, revised.Preview.Sequence.Tracks[0].RenderQueue);
    }

    private async Task<ProjectFile> Create(bool adjustment = false)
    {
        var title = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 2) { Text = new("Original"), FieldName = "Title" };
        var track = new Track(Guid.NewGuid(), "Title", TrackKind.Standard) { Clips = [title] };
        var filter = new Track(Guid.NewGuid(), "Glow", TrackKind.Standard)
        {
            Clips = [new(Guid.NewGuid(), "Grade", ClipKind.Adjustment, 0, 2)]
        };
        var project = ProjectCreationService.Create(root.FullName, new ProjectDocument("Original", 320, 180, new(30))
        {
            Sequence = new() { Tracks = adjustment ? [filter, track] : [track] }
        });
        var doc = await CompositionVariants.CreateAsync(project, project.Document.TimelineId, "Vertical");
        return ProjectStore.Persist(project with { Document = doc });
    }

    private static TimelineDocument Current(ProjectDocument doc) =>
        TimelineFiles.Capture(doc).Timelines.Single(t => t.Id == doc.TimelineId);

    private static TimelineDocument Source(ProjectDocument doc) =>
        doc.Timelines.Single(t => t.Id == Current(doc).Variant!.SourceId);

    private static ProjectFile Changed(ProjectFile file, params TimelineDocument[] changes)
    {
        var doc = TimelineFiles.Capture(file.Document);
        var next = doc.Timelines.Select(t => changes.FirstOrDefault(c => c.Id == t.Id) ?? t).ToArray();
        var active = next.Single(t => t.Id == doc.TimelineId);
        return file with { Document = doc with { Timelines = next, Sequence = active.Sequence } };
    }

    private static TimelineDocument ReplaceLayer(TimelineDocument document, Func<Clip, Clip> update)
    {
        var track = document.Sequence.Tracks[0];
        return document with
        {
            Sequence = document.Sequence with { Tracks = [track with { Clips = [update(track.Clips[0])] }] }
        };
    }

    private static CompositionUpdate Choose(CompositionUpdate update, VariantConflict conflict, VariantChoice choice, Guid? target = null) =>
        CompositionVariants.Resolve(update, new Dictionary<string, VariantResolution> { [conflict.Id] = new(choice, target) });

    public void Dispose() => root.Delete(true);
}
