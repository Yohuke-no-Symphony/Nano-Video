using System.Text.Json;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

internal sealed class VariantRefreshSession(ProjectFile project, bool persist, CancellationToken token)
{
    private readonly ProjectVersions versions = new(project);
    private readonly Dictionary<Guid, bool> finished = [];
    private readonly List<Guid> path = [];
    private readonly Dictionary<Guid, CompositionUpdate> conflicts = [];
    private readonly Dictionary<Guid, VariantRefreshFailure> failures = [];
    private readonly Dictionary<string, Task<ProjectDocument>> bases = [];
    private readonly Dictionary<Guid, Task<ProjectVersion>> captures = [];
    private readonly Dictionary<string, string> pending = [];
    private readonly Dictionary<Guid, (string? Expected, string Updated)> accepted = [];
    private readonly List<Guid> updated = [];
    private ProjectDocument document = project.Document;
    private Dictionary<Guid, TimelineDocument> timelines = [];

    internal async Task<VariantRefresh> RunAsync()
    {
        token.ThrowIfCancellationRequested();
        if (document.Timelines.All(item => item.Variant is null))
        {
            return new(document, [], [], []);
        }
        document = TimelineFiles.Capture(document);
        timelines = document.Timelines.ToDictionary(item => item.Id);
        var completed = false;
        try
        {
            if (persist)
            {
                foreach (var timeline in document.Timelines)
                {
                    await VisitAsync(timeline.Id).ConfigureAwait(false);
                }
            }
            else
            {
                await VisitAsync(document.TimelineId).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
            completed = true;
        }
        finally
        {
            if (pending.Count > 0)
            {
                versions.FinishRefresh(pending, completed ? accepted : []);
            }
        }
        return new(updated.Count == 0 ? project.Document : document, [.. updated], [.. conflicts.Values], [.. failures.Values]);
    }

    private async Task<bool> VisitAsync(Guid id)
    {
        token.ThrowIfCancellationRequested();
        if (finished.TryGetValue(id, out var ready))
        {
            return ready;
        }
        if (!timelines.TryGetValue(id, out var current))
        {
            // Let the three-way merge report source removal with any unrecoverable local changes and their versions.
            return true;
        }
        var start = path.IndexOf(id);
        if (start >= 0)
        {
            var message = LanguageCatalog.Format("CompositionCircularReference",
                string.Join(" → ", path.Skip(start).Append(id).Select(key => timelines[key].Name)));
            foreach (var key in path.Skip(start).Where(key => timelines[key].Variant is not null))
            {
                failures.TryAdd(key, new(key, message));
            }
            return false;
        }
        path.Add(id);
        ready = current.Variant is null || await VisitAsync(current.Variant.SourceId).ConfigureAwait(false);
        foreach (var child in current.Sequence.Tracks.SelectMany(track => track.Clips)
            .Select(clip => clip.CompositionId).OfType<Guid>().Distinct())
        {
            ready &= await VisitAsync(child).ConfigureAwait(false);
        }
        path.RemoveAt(path.Count - 1);
        if (ready && current.Variant is not null)
        {
            try
            {
                ready = await AdvanceAsync(current).ConfigureAwait(false);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or
                JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException or NotSupportedException)
            {
                failures.Add(id, new(id, error.Message));
                ready = false;
            }
        }
        finished.Add(id, ready);
        return ready;
    }

    private async Task<bool> AdvanceAsync(TimelineDocument current)
    {
        var file = project with { Document = document };
        var id = current.Variant!.BaseVersion;
        if (!bases.TryGetValue(id, out var reading))
        {
            reading = versions.ReadAsync(id, token);
            bases.Add(id, reading);
        }
        var basis = await reading.ConfigureAwait(false);
        var update = await CompositionVariants.CheckForExportAsync(file, current.Id, basis, token).ConfigureAwait(false);
        if (update.Conflicts.Length > 0)
        {
            conflicts.Add(current.Id, update);
            return false;
        }
        if (!update.HasChanges)
        {
            return true;
        }
        var candidate = update.Candidate;
        if (persist)
        {
            if (!captures.TryGetValue(update.SourceId, out var task))
            {
                // Skip media copies for read-only checks and unchanged sources. Variants sharing a source reuse the same bytes and baseline.
                task = CaptureAsync(update.SourceId);
                captures.Add(update.SourceId, task);
            }
            var captured = await task.ConfigureAwait(false);
            candidate = candidate with { Variant = candidate.Variant! with { BaseVersion = captured.Id } };
        }
        document = CompositionVariants.Replace(document, candidate);
        if (persist)
        {
            accepted.Add(current.Id, (update.Input.RegisteredBase, candidate.Variant!.BaseVersion));
        }
        timelines[current.Id] = candidate;
        updated.Add(current.Id);
        return true;
    }

    private async Task<ProjectVersion> CaptureAsync(Guid sourceId)
    {
        var file = project with { Document = TimelineFiles.Activate(document, sourceId) };
        var reference = $"refresh-{Guid.NewGuid():N}";
        var captured = await new ProjectVersions(file).SaveAsync(reference, token: token).ConfigureAwait(false);
        pending.Add(reference, captured.Id);
        return captured;
    }
}
