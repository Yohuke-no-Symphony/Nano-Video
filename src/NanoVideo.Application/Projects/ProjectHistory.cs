using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public sealed class ProjectHistory
{
    private readonly Stack<TimelineHistoryEntry> undo = new();
    private readonly Stack<TimelineHistoryEntry> redo = new();

    public IEnumerable<ProjectDocument> Snapshots => undo.Concat(redo).Select(item => item.Document);

    public string? ActionName(bool isUndo) => Peek(isUndo)?.Action;

    public Guid? EditId(bool isUndo) => Peek(isUndo)?.Id;

    public (Guid Id, string? Action)? Available(ProjectDocument current, bool isUndo)
    {
        if (!(isUndo ? undo : redo).TryPeek(out var item) || item.Document.TimelineId != current.TimelineId ||
            !CanResolve(item.Document, References(current)))
        {
            return null;
        }
        return (item.Id, item.Action);
    }

    private static HashSet<Guid> References(ProjectDocument current) => current.Assets.Select(a => a.Id)
        .Concat(current.Resources.Select(r => r.Id)).Concat(current.Scripts.Select(s => s.Id))
        .Concat(current.Graphs.Select(g => g.Id)).ToHashSet();

    private static bool CanResolve(ProjectDocument stored, HashSet<Guid> available)
    {
        // Components and instance inputs can reference fonts, styles and materials. Check those dependencies before restoring a snapshot.
        var required = ProjectReferences.Media(stored.Sequence)
            .Concat(ResourceReferences.TimelineResources(stored.Sequence))
            .Concat(ProjectReferences.Effects(stored.Sequence).Select(e => e.GraphId)
                .Where(id => stored.Graphs.Any(g => g.Id == id)));
        return (!stored.MasterId.HasValue || available.Contains(stored.MasterId.Value)) &&
            required.All(id => id == Guid.Empty || available.Contains(id));
    }

    private TimelineHistoryEntry? Peek(bool isUndo) =>
        (isUndo ? undo : redo).TryPeek(out var item) && !item.Suspended ? item : null;

    public void Record(ProjectDocument previous, string? action = null)
    {
        undo.Push(new(Guid.NewGuid(), previous, action));
        redo.Clear();
    }

    // Restore only this video's history when switching timelines so stale snapshots cannot roll back other videos or shared scripts.
    public void Rebase(ProjectDocument current)
    {
        if (undo.Count == 0 && redo.Count == 0)
        {
            return;
        }
        var children = CompositionGraph.Candidates(current).Select(t => t.Id).ToHashSet();
        var references = References(current);
        RebaseStack(undo);
        RebaseStack(redo);

        void RebaseStack(Stack<TimelineHistoryEntry> stack)
        {
            var previous = current;
            var rebased = new Stack<TimelineHistoryEntry>();
            foreach (var entry in stack)
            {
                var item = entry.Document;
                if (item.TimelineId != current.TimelineId || item.Timelines.Length == 0)
                {
                    continue;
                }
                var old = TimelineFiles.Capture(item).Timelines.Single(t => t.Id == item.TimelineId);
                if (old.Sequence.Tracks.SelectMany(t => t.Clips).Any(c => c.CompositionId is { } child && !children.Contains(child)))
                {
                    continue;
                }
                if (!CanResolve(item, references))
                {
                    // Undoing a project change can remove a dependency temporarily. Keep the snapshot so redo can restore its timeline history.
                    rebased.Push(entry with { Suspended = true });
                    continue;
                }
                var updated = previous.Timelines.Select(t => t.Id == old.Id ? old with { Name = t.Name, Path = t.Path } : t).ToArray();
                var restored = TimelineFiles.Activate(previous with { Timelines = updated }, old.Id);
                previous = ScriptAssets.Normalize(ClipLinks.Rebase(previous, restored, item));
                rebased.Push(entry with { Document = previous, Suspended = false });
            }
            stack.Clear();
            foreach (var item in rebased)
            {
                stack.Push(item);
            }
        }
    }

    public ProjectDocument Undo(ProjectDocument current) => Move(undo, redo, current);
    public ProjectDocument Redo(ProjectDocument current) => Move(redo, undo, current);

    private static ProjectDocument Move(Stack<TimelineHistoryEntry> source,
        Stack<TimelineHistoryEntry> destination,
        ProjectDocument current)
    {
        if (!source.TryPeek(out var project) || project.Suspended)
        {
            return current;
        }
        source.Pop();
        destination.Push(project with { Document = current });
        return project.Document with { TimelineFiles = current.TimelineFiles, GraphFiles = current.GraphFiles };
    }
}
