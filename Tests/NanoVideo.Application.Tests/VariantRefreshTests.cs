using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests;

public sealed class VariantRefreshTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-refresh-");

    [Fact]
    public async Task ReversedChainUpdatesInDependencyOrderAndMultipleUsesAreVisitedOnce()
    {
        var file = await ChainAsync();
        var ids = Ids(file);
        var changed = ReplaceText(file, "Source", "Second");
        var versions = new ProjectVersions(changed);
        var before = versions.References().OrderBy(item => item.Key, StringComparer.Ordinal).ToArray();
        var preview = await CompositionVariants.RefreshOutputAsync(changed);
        Assert.Empty(preview.Failures);
        Assert.Empty(preview.Conflicts);
        Assert.Equal([ids["Child"], ids["Grandchild"]], preview.Updated);
        Assert.Equal("Second", Content(preview.Document, "Grandchild"));
        Assert.Equal("First", Content(preview.Document, "Sibling"));
        Assert.Equal("First", Content(changed.Document, "Grandchild"));
        Assert.Equal(before, versions.References().OrderBy(item => item.Key, StringComparer.Ordinal));

        var result = await CompositionVariants.RefreshAsync(changed);
        Assert.Empty(result.Conflicts);
        Assert.Empty(result.Failures);
        Assert.Equal(3, result.Updated.Length);
        Assert.True(Array.IndexOf(result.Updated, ids["Child"]) < Array.IndexOf(result.Updated, ids["Grandchild"]));
        Assert.Equal("Second", Content(result.Document, "Grandchild"));
        Assert.Equal("Second", Content(result.Document, "Sibling"));
        Assert.Equal(ids["Output"], result.Document.TimelineId);
        var child = result.Document.Timelines.Single(t => t.Id == ids["Child"]);
        var sibling = result.Document.Timelines.Single(t => t.Id == ids["Sibling"]);
        Assert.Equal(child.Variant!.BaseVersion, sibling.Variant!.BaseVersion);
        var after = versions.References();
        Assert.Equal(child.Variant.BaseVersion, after[$"variant-{child.Id:N}-base"]);
        Assert.DoesNotContain(after.Keys, key => key.StartsWith("refresh-", StringComparison.Ordinal));
        var unchanged = await CompositionVariants.RefreshAsync(file with { Document = result.Document });
        Assert.Empty(unchanged.Updated);
        Assert.Empty(unchanged.Failures);
        Assert.Empty(unchanged.Conflicts);
        Assert.Same(result.Document, unchanged.Document);
        Assert.Equal(after.OrderBy(item => item.Key, StringComparer.Ordinal), versions.References().OrderBy(item => item.Key, StringComparer.Ordinal));
    }

    [Fact]
    public async Task ConflictStopsItsDescendantsButIndependentSiblingsContinue()
    {
        var file = await ChainAsync();
        var ids = Ids(file);
        var changed = ReplaceText(ReplaceText(file, "Child", "Local"), "Source", "Incoming");
        var originalChild = changed.Document.Timelines.Single(t => t.Id == ids["Child"]);
        var result = await CompositionVariants.RefreshAsync(changed);
        Assert.Empty(result.Failures);
        var conflict = Assert.Single(result.Conflicts);
        Assert.Equal(ids["Child"], conflict.VariantId);
        Assert.Contains(ids["Output"], conflict.AffectedTimelineIds);
        Assert.Same(originalChild, result.Document.Timelines.Single(t => t.Id == ids["Child"]));
        Assert.Equal("First", Content(result.Document, "Grandchild"));
        Assert.Equal("Incoming", Content(result.Document, "Sibling"));
        Assert.Equal(ids["Sibling"], Assert.Single(result.Updated));
        var output = new ProjectVersions(changed);
        Assert.Equal(ids["Child"], Assert.Single(await output.ConflictsAsync()).VariantId);
        var sibling = changed with { Document = TimelineFiles.Select(changed.Document, ids["Sibling"]) };
        Assert.Empty(await new ProjectVersions(sibling).ConflictsAsync());
        Assert.Equal("Incoming", Content((await CompositionVariants.RefreshOutputAsync(sibling)).Document, "Sibling"));
    }

    [Fact]
    public async Task MissingBasisAndCyclicLineagesAreReportedOnlyForTheAffectedBranch()
    {
        var file = await ChainAsync();
        var ids = Ids(file);
        var changed = ReplaceText(file, "Source", "Newest");
        var missing = Edit(changed, "Grandchild", t => t with
        {
            Variant = t.Variant! with { BaseVersion = new string('A', 64) }
        });
        var result = await CompositionVariants.RefreshAsync(missing);
        Assert.Equal(ids["Grandchild"], Assert.Single(result.Failures).VariantId);
        Assert.Equal("Newest", Content(result.Document, "Sibling"));
        Assert.Equal("First", Content(result.Document, "Grandchild"));
        var unrelated = missing with { Document = TimelineFiles.Select(missing.Document, ids["Sibling"]) };
        Assert.Empty((await CompositionVariants.RefreshOutputAsync(unrelated)).Failures);
        var loop = Edit(changed, "Child", t => t with
        {
            Variant = t.Variant! with { SourceId = ids["Grandchild"] }
        });
        var cycle = await CompositionVariants.RefreshAsync(loop);
        Assert.Equal(2, cycle.Failures.Length);
        Assert.All(cycle.Failures, failure =>
        {
            Assert.Contains("Child", failure.Message);
            Assert.Contains("Grandchild", failure.Message);
        });
        Assert.Equal(ids["Sibling"], Assert.Single(cycle.Updated));
        Assert.Equal("Newest", Content(cycle.Document, "Sibling"));
    }

    [Fact]
    public async Task MissingSourceRemainsAResolvableIssueAndCancellationNeverPublishesAReplacement()
    {
        var file = await ChainAsync();
        var ids = Ids(file);
        var missing = file with
        {
            Document = file.Document with { Timelines = file.Document.Timelines.Where(t => t.Id != ids["Source"]).ToArray() }
        };
        var issue = await CompositionVariants.RefreshOutputAsync(missing);
        Assert.Empty(issue.Failures);
        var conflict = Assert.Single(issue.Conflicts);
        Assert.Equal(ids["Child"], conflict.VariantId);
        Assert.Equal(VariantConflictKind.MissingSource, Assert.Single(conflict.Conflicts).Kind);
        Assert.Same(missing.Document, issue.Document);
        var versions = new ProjectVersions(file);
        var before = versions.References().OrderBy(pair => pair.Key, StringComparer.Ordinal).ToArray();
        var changed = ReplaceText(file, "Source", "Changed");
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CompositionVariants.RefreshAsync(changed, stop.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CompositionVariants.RefreshOutputAsync(changed, stop.Token));
        Assert.Equal(before, versions.References().OrderBy(pair => pair.Key, StringComparer.Ordinal));
    }

    [Fact]
    public async Task EmptyCheckDoesNotCopyMissingMediaAndFailedCaptureLeavesOtherBranchesUsable()
    {
        var path = Path.Combine(root.FullName, "linked.mp4");
        File.WriteAllText(path, "media");
        var media = new ProjectAsset(Guid.NewGuid(), AssetKind.Video, path, true);
        var source = Timeline("Source", Text("First"));
        var film = Timeline("Film", new Clip(Guid.NewGuid(), "Video", ClipKind.Video, 0, 1) { AssetId = media.Id });
        var file = Project(source, film);
        file = file with { Document = file.Document with { Assets = [media] } };
        file = await AddVariantAsync(file, film.Id, "Clip");
        var clipId = file.Document.TimelineId;
        file = await AddVariantAsync(file, source.Id, "Title");
        File.Delete(path);
        var empty = await CompositionVariants.RefreshAsync(file);
        Assert.Same(file.Document, empty.Document);
        Assert.Empty(empty.Failures);
        var changed = Edit(ReplaceText(file, "Source", "Next"), "Film", t => t with { Width = 640 });
        var result = await CompositionVariants.RefreshAsync(changed);
        Assert.Equal(clipId, Assert.Single(result.Failures).VariantId);
        Assert.Equal("Next", Content(result.Document, "Title"));
        Assert.Equal(320, result.Document.Timelines.Single(t => t.Id == clipId).Width);
        Assert.DoesNotContain(new ProjectVersions(file).References().Keys, name => name.StartsWith("refresh-", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ExplicitCleanupProtectsHistoryAndReplacedValidOutputsUntilHistoryExpires()
    {
        var source = Timeline("Source", Text("First"));
        var file = Project(source);
        var variant = await AddVariantAsync(file, source.Id, "Variant");
        var id = variant.Document.TimelineId;
        var initial = new ProjectVersions(variant);
        var valid = initial.ValidVersion()!;
        var basis = variant.Document.Timelines.Single(t => t.Id == id).Variant!.BaseVersion;
        var retained = initial.ProtectedVersions();
        Assert.Contains(valid, retained);
        Assert.Contains(basis, retained);
        var advanced = await CompositionVariants.RefreshAsync(ReplaceText(variant, "Source", "New"));
        var next = variant with { Document = advanced.Document };
        var current = await CompositionVariants.RememberValidAsync(next, id);
        _ = await CompositionVariants.CheckAsync(next, id);
        Assert.DoesNotContain($"variant-{id:N}-pending", initial.References().Keys);
        initial.Retain(ProjectVersions.OutputReference(id), current.Id);
        var versions = new ProjectVersions(file);
        var manual = await versions.SaveAsync("user-approval");
        versions.CollectHistory([variant.Document, next.Document], retained);
        Assert.Equal(current.Id, initial.ValidVersion());
        Assert.Equal(valid, (await versions.VerifyAsync(valid)).Id);
        Assert.Equal(basis, (await versions.VerifyAsync(basis)).Id);
        versions.CollectHistory([]);
        var only = Assert.Single(versions.References());
        Assert.Equal("user-approval", only.Key);
        Assert.Equal(manual.Id, only.Value);
        await Assert.ThrowsAsync<InvalidDataException>(() => versions.ReadAsync(current.Id));
        await Assert.ThrowsAsync<InvalidDataException>(() => versions.ReadAsync(valid));
    }

    [Fact]
    public async Task UnchangedAndDismissedReviewsDoNotPinArtifactsAndOldPendingReferencesCanBeCollected()
    {
        var source = Timeline("Source", Text("First"));
        var file = await AddVariantAsync(Project(source), source.Id, "Variant");
        var id = file.Document.TimelineId;
        var store = new ProjectVersions(file);
        var before = store.References();
        var versions = Path.Combine(root.FullName, "versions");
        string[] Files() => Directory.GetFiles(versions, "*", SearchOption.AllDirectories).Order().ToArray();
        var files = Files();
        var unchanged = await CompositionVariants.CheckAsync(file, id);
        Assert.False(unchanged.HasChanges);
        Assert.Equal(before, store.References());
        var edit = ReplaceText(file, "Source", "Review this");
        var update = await CompositionVariants.CheckAsync(edit, id);
        Assert.True(update.CanApply);
        Assert.Equal(before, store.References());
        Assert.Equal(files, Files());

        var activeSource = edit with { Document = TimelineFiles.Select(edit.Document, source.Id) };
        var legacy = await new ProjectVersions(activeSource).SaveAsync($"variant-{id:N}-pending");
        Assert.Equal(update.SourceVersion, legacy.Id);
        var cleaned = store.CollectHistory([]);
        Assert.Equal(1, cleaned.Versions);
        Assert.Equal(before, store.References());
        await Assert.ThrowsAsync<InvalidDataException>(() => store.ReadAsync(legacy.Id));
        var applied = await CompositionVariants.ApplyAsync(edit, update);
        Assert.Equal("Review this", Content(applied, "Variant"));
        Assert.Equal(update.SourceVersion, store.References()[$"variant-{id:N}-base"]);
        Assert.Equal(update.SourceVersion, (await store.VerifyAsync(update.SourceVersion)).Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChangedMediaInvalidatesReviewWithoutReplacingTheBasisOrRetainingTemporaryObjects(bool linked)
    {
        var path = linked ? Path.Combine(root.FullName, "clip.mp4") : "Assets/clip.mp4";
        var disk = Path.GetFullPath(path, root.FullName);
        Directory.CreateDirectory(Path.GetDirectoryName(disk)!);
        File.WriteAllText(disk, "original");
        var media = new ProjectAsset(Guid.NewGuid(), AssetKind.Video, path, linked);
        var source = Timeline("Source", new Clip(Guid.NewGuid(), "Video", ClipKind.Video, 0, 2) { AssetId = media.Id });
        var file = Project(source);
        file = await AddVariantAsync(file with { Document = file.Document with { Assets = [media] } }, source.Id, "Variant");
        var id = file.Document.TimelineId;
        var store = new ProjectVersions(file);
        var before = store.References();
        var edit = Edit(file, "Source", t => t with { Width = 640 });
        var check = await CompositionVariants.CheckAsync(edit, id);
        var stamp = File.GetLastWriteTimeUtc(disk);
        File.WriteAllText(disk, "modified");
        File.SetLastWriteTimeUtc(disk, stamp);
        await Assert.ThrowsAsync<VariantStaleException>(() => CompositionVariants.ApplyAsync(edit, check));
        Assert.Equal(before, store.References());
        Assert.Equal(new VersionCleanup(0, 0, 0), store.CollectHistory([]));
        var next = await CompositionVariants.CheckAsync(edit, id);
        var result = await CompositionVariants.ApplyAsync(edit, next);
        Assert.Equal(next.SourceVersion, result.Timelines.Single(t => t.Id == id).Variant!.BaseVersion);
        var saved = await store.VerifyAsync(next.SourceVersion);
        Assert.Equal(!linked, saved.Dependencies.Single(d => d.Id == media.Id).Stored);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EarlierReviewCannotOverwriteANewerAcceptedBase(bool automatic)
    {
        var source = Timeline("Source", Text("First"));
        var file = await AddVariantAsync(Project(source), source.Id, "Variant");
        var id = file.Document.TimelineId;
        var earlier = ReplaceText(file, "Source", "Earlier");
        var oldReview = await CompositionVariants.CheckAsync(earlier, id);
        var newer = ReplaceText(file, "Source", "Newer");
        var accepted = automatic ? (await CompositionVariants.RefreshAsync(newer)).Document :
            await CompositionVariants.ApplyAsync(newer, await CompositionVariants.CheckAsync(newer, id));
        var store = new ProjectVersions(newer with { Document = accepted });
        var saved = store.References();
        var basis = accepted.Timelines.Single(t => t.Id == id).Variant!.BaseVersion;
        Assert.Equal(basis, saved[$"variant-{id:N}-base"]);
        await Assert.ThrowsAsync<VariantStaleException>(() => CompositionVariants.ApplyAsync(earlier, oldReview));
        Assert.Equal(saved, store.References());
        Assert.Equal("Newer", Content(await store.ReadAsync(basis), "Source"));
        Assert.DoesNotContain(store.References().Keys, key => key.EndsWith("-pending", StringComparison.Ordinal));
    }

    [Fact]
    public async Task UnmatchedEditsKeepTheirFormerBasesWithoutNamedReferences()
    {
        var source = Timeline("Source", Text("First"));
        var file = await AddVariantAsync(Project(source), source.Id, "Variant");
        var original = file.Document.Timelines.Single(t => t.Variant is not null).Variant!.BaseVersion;
        var changed = await CompositionVariants.RefreshAsync(ReplaceText(file, "Source", "Next"));
        var after = file with { Document = changed.Document };
        var unmatched = Edit(after, "Variant", t => t with
        {
            Variant = t.Variant! with { Unmatched = [new(Guid.NewGuid(), "Sequence", null, original, "{}", "{}")] }
        });
        var versions = new ProjectVersions(unmatched);
        foreach (var name in versions.References().Keys)
        {
            versions.Release(name);
        }
        versions.Collect();
        Assert.Equal(original, (await versions.VerifyAsync(original)).Id);
        new ProjectVersions(after).Collect();
        await Assert.ThrowsAsync<InvalidDataException>(() => versions.ReadAsync(original));
    }

    private async Task<ProjectFile> ChainAsync()
    {
        var source = Timeline("Source", Text("First"));
        var file = await AddVariantAsync(Project(source), source.Id, "Child");
        file = await AddVariantAsync(file, file.Document.TimelineId, "Grandchild");
        var grandchild = file.Document.TimelineId;
        file = await AddVariantAsync(file, source.Id, "Sibling");
        var uses = Enumerable.Range(0, 10).Select(i => new Clip(Guid.NewGuid(), "Clip", ClipKind.Composition, i, 1)
            { CompositionId = grandchild }).ToArray();
        var output = Timeline("Output", uses);
        var document = file.Document with { Timelines = [output, .. file.Document.Timelines.Reverse()] };
        return file with { Document = TimelineFiles.Select(document, output.Id) };
    }

    private static async Task<ProjectFile> AddVariantAsync(ProjectFile file, Guid source, string name) =>
        file with { Document = await CompositionVariants.CreateAsync(file, source, name) };

    private ProjectFile Project(TimelineDocument source, params TimelineDocument[] others) =>
        new(Path.Combine(root.FullName, "Show.nvproj"), new ProjectDocument("Show", 320, 180, new(30))
        {
            Timelines = [source, .. others], TimelineId = source.Id, TimelineName = source.Name, Sequence = source.Sequence
        });

    private static TimelineDocument Timeline(string name, params Clip[] clips) =>
        new(Guid.NewGuid(), name, $"Assets/{name}.nvtimeline", 320, 180, new(30))
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Layer", TrackKind.Standard) { Clips = clips }] }
        };

    private static Clip Text(string value) => new(Guid.NewGuid(), "Title", ClipKind.Text, 0, 1) { Text = new(value) };

    private static Dictionary<string, Guid> Ids(ProjectFile file) =>
        file.Document.Timelines.ToDictionary(t => t.Name, t => t.Id);

    private static string Content(ProjectDocument document, string name) =>
        document.Timelines.Single(t => t.Name == name).Sequence.Tracks.Single().Clips.Single().Text!.Content;

    private static ProjectFile Edit(ProjectFile file, string name, Func<TimelineDocument, TimelineDocument> edit)
    {
        var document = TimelineFiles.Capture(file.Document);
        var timelines = document.Timelines.Select(t => t.Name == name ? edit(t) : t).ToArray();
        return file with
        {
            Document = document with { Timelines = timelines, Sequence = timelines.Single(t => t.Id == document.TimelineId).Sequence }
        };
    }

    private static ProjectFile ReplaceText(ProjectFile file, string name, string value) =>
        Edit(file, name, timeline =>
        {
            var track = timeline.Sequence.Tracks.Single();
            var clip = track.Clips.Single();
            return timeline with { Sequence = new() { Tracks = [track with { Clips = [clip with { Text = new(value) }] }] } };
        });

    public void Dispose() => root.Delete(true);
}
