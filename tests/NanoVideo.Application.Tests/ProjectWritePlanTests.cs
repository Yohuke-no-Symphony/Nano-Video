using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests;

public sealed class ProjectWritePlanTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-write-plan-");

    [Fact]
    public void EveryPublishFailureRestoresTheManifestMetadataTimelineAndResources()
    {
        var original = Initial();
        var before = Snapshot();
        var proposed = Proposed(original);
        int count;
        using (var probe = ProjectWritePlan.Prepare(proposed))
        {
            Assert.Equal(before, Snapshot());
            Assert.Equal(original.Path, probe.Paths.Last());
            Assert.Contains(probe.Paths, path => path.EndsWith(".nvgraph.meta", StringComparison.Ordinal));
            count = probe.Paths.Count;
            Assert.True(count >= 6);
        }
        for (var at = 0; at < count; at++)
        {
            using (var plan = ProjectWritePlan.Prepare(proposed))
            {
                var index = 0;
                var failure = Assert.Throws<IOException>(() => plan.Commit(_ =>
                {
                    if (index++ == at)
                    {
                        throw new IOException("failure injection");
                    }
                }));
                Assert.Equal("failure injection", failure.Message);
                Assert.Equal(before, Snapshot());
            }
            Assert.Empty(root.GetDirectories(".nv-write-*"));
            Assert.Single(ProjectStore.Open(original.Path).Document.Timelines);
        }
        using var complete = ProjectWritePlan.Prepare(proposed);
        var committed = complete.Commit();
        Assert.Throws<InvalidOperationException>(() => complete.Commit());
        Assert.False(TimelineFiles.HasExternalChanges(committed));
        var reopened = ProjectStore.Open(committed.Path);
        Assert.Equal(2, reopened.Document.Timelines.Length);
        Assert.Single(reopened.Document.Graphs);
        Assert.Equal("new", Assert.Single(reopened.Document.Resources).Source);
    }

    [Fact]
    public void CancellationDuringPreparationAndBeforeCommitNeverPublishes()
    {
        var original = Initial();
        var before = Snapshot();
        using var cancellation = new CancellationTokenSource();
        using (var plan = ProjectWritePlan.Prepare(Proposed(original), cancellation.Token))
        {
            cancellation.Cancel();
            Assert.Throws<OperationCanceledException>(() => plan.Commit());
        }
        Assert.Throws<OperationCanceledException>(() => ProjectWritePlan.Prepare(Proposed(original), cancellation.Token));
        Assert.Equal(before, Snapshot());
        Assert.Empty(root.GetDirectories(".nv-write-*"));
    }

    [Fact]
    public void ExternalChangeAfterPreflightIsNeverOverwritten()
    {
        var original = Initial();
        var before = Snapshot();
        using var plan = ProjectWritePlan.Prepare(Proposed(original));
        var file = Path.Combine(root.FullName, "Assets", "colors.hlsli");
        File.WriteAllText(file, "external");
        Assert.Throws<IOException>(() => plan.Commit());
        before["Assets/colors.hlsli"] = Convert.ToHexString(File.ReadAllBytes(file));
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void RecoveryRetainsOriginalWhenANewWriterChangesAnAlreadyPublishedFile()
    {
        var original = Initial();
        var manifest = File.ReadAllText(original.Path);
        string recovery;
        using (var plan = ProjectWritePlan.Prepare(Proposed(original)))
        {
            var first = plan.Paths.First();
            var failure = Assert.Throws<ProjectRecoveryException>(() => plan.Commit(path =>
            {
                if (path == original.Path)
                {
                    File.WriteAllText(first, "someone else's edit");
                    throw new IOException("publish failed");
                }
            }));
            recovery = failure.RecoveryDirectory;
            Assert.Contains(first, failure.AffectedPaths);
            Assert.Contains(first, failure.CommittedPaths);
            Assert.NotEmpty(failure.RestoredPaths);
            Assert.DoesNotContain(first, failure.RestoredPaths);
            Assert.Equal(failure.CommittedPaths.Count, failure.RestoredPaths.Count + 1);
            Assert.Equal("someone else's edit", File.ReadAllText(first));
            Assert.Equal(manifest, File.ReadAllText(original.Path));
        }
        Assert.True(File.Exists(Path.Combine(recovery, "recovery.json")));
        Assert.Contains(Directory.EnumerateFiles(recovery, "*.old"), saved => File.ReadAllText(saved) == "old");
        var blocked = Assert.Throws<ProjectRecoveryException>(() => ProjectStore.Persist(original));
        Assert.Equal(recovery, blocked.RecoveryDirectory);
        var remaining = Assert.Single(blocked.AffectedPaths);
        Assert.Equal("someone else's edit", File.ReadAllText(remaining));
        Assert.Contains(remaining, blocked.CommittedPaths);
        Assert.NotEmpty(blocked.RestoredPaths);
        Assert.Throws<ProjectRecoveryException>(() => ProjectWritePlan.CheckRecovery(root.FullName, remaining));
        ProjectWritePlan.CheckRecovery(root.FullName, Path.Combine(root.FullName, "Assets", "unrelated.txt"));
        // Retry explicitly only after the operator preserves both versions, restores the original and moves the recovery directory.
        File.Copy(Directory.EnumerateFiles(recovery, "*.old").Single(saved => File.ReadAllText(saved) == "old"), remaining, true);
        Directory.Move(recovery, Path.Combine(root.FullName, "Reviewed"));
        Assert.Equal("new", Assert.Single(ProjectStore.Persist(Proposed(original)).Document.Resources).Source);
    }

    [Fact]
    public void ResourceOnlyCommitDoesNotPublishChangesToUntouchedDocuments()
    {
        var original = Initial();
        var input = Proposed(original);
        var snapshot = Snapshot();
        using var plan = ProjectWritePlan.PrepareResources(input);
        Assert.EndsWith("colors.hlsli", Assert.Single(plan.Paths));
        var result = plan.Commit();
        Assert.Equal(2, result.Document.Timelines.Length);
        var reopened = ProjectStore.Open(result.Path);
        Assert.Single(reopened.Document.Timelines);
        Assert.Equal("new", Assert.Single(reopened.Document.Resources).Source);
        snapshot["Assets/colors.hlsli"] = Convert.ToHexString("new"u8);
        Assert.Equal(snapshot, Snapshot());
    }

    private ProjectFile Initial()
    {
        var input = ProjectDocument.CreateDefault("Work") with
        {
            Resources = [new(Guid.NewGuid(), "Assets/colors.hlsli", "old")]
        };
        return ProjectStore.Persist(new(Path.Combine(root.FullName, "Work.nvproj"), input));
    }

    private static ProjectFile Proposed(ProjectFile file)
    {
        var changed = file.Document with
        {
            Width = 1280,
            Resources = [file.Document.Resources[0] with { Source = "new" }],
            Graphs = [new GraphAsset(Guid.NewGuid(), "Pass", new NodeGraph([], [])) { Kind = GraphKind.Filter }]
        };
        return file with { Document = TimelineFiles.Create(changed, "Second") };
    }

    private SortedDictionary<string, string> Snapshot()
    {
        var result = new SortedDictionary<string, string>();
        foreach (var file in root.EnumerateFiles("*", SearchOption.AllDirectories))
        {
            var path = Path.GetRelativePath(root.FullName, file.FullName).Replace('\\', '/');
            if (!path.StartsWith(".nv-write-", StringComparison.Ordinal))
            {
                result[path] = Convert.ToHexString(File.ReadAllBytes(file.FullName));
            }
        }
        return result;
    }

    public void Dispose() => root.Delete(true);
}
