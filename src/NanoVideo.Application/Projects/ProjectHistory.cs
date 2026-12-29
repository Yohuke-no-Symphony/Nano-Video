using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public sealed class ProjectHistory
{
    private readonly Stack<(ProjectDocument Document, string? Action)> undo = new();
    private readonly Stack<(ProjectDocument Document, string? Action)> redo = new();

    public IEnumerable<ProjectDocument> Snapshots => undo.Concat(redo).Select(item => item.Document);

    public string? ActionName(bool isUndo) => (isUndo ? undo : redo).TryPeek(out var item) ? item.Action : null;

    public void Record(ProjectDocument previous, string? action = null)
    {
        undo.Push((previous, action));
        redo.Clear();
    }

    // 切回时间轴时只恢复该视频的历史，避免旧快照把其他视频和共享脚本回滚。
    public void Rebase(ProjectDocument current)
    {
        if (undo.Count == 0 && redo.Count == 0)
        {
            return;
        }
        var children = CompositionGraph.Candidates(current).Select(t => t.Id).ToHashSet();
        var assets = current.Assets.Select(asset => asset.Id).ToHashSet();
        RebaseStack(undo);
        RebaseStack(redo);

        void RebaseStack(Stack<(ProjectDocument Document, string? Action)> stack)
        {
            var previous = current;
            var rebased = new Stack<(ProjectDocument Document, string? Action)>();
            foreach (var (item, action) in stack)
            {
                if (item.TimelineId != current.TimelineId || item.Timelines.Length == 0)
                {
                    continue;
                }
                var old = TimelineFiles.Capture(item).Timelines.Single(t => t.Id == item.TimelineId);
                if (old.MasterId is { } master && !assets.Contains(master) ||
                    old.Sequence.Tracks.SelectMany(t => t.Clips).Any(c => c.CompositionId is { } child && !children.Contains(child)) ||
                    ProjectReferences.Media(old.Sequence).Any(id => !assets.Contains(id)) ||
                    ProjectReferences.Effects(old.Sequence).Any(effect => item.Graphs.Any(g => g.Id == effect.GraphId)
                        && current.Graphs.All(g => g.Id != effect.GraphId)))
                {
                    continue;
                }
                var updated = previous.Timelines.Select(t => t.Id == old.Id ? old with { Name = t.Name, Path = t.Path } : t).ToArray();
                var restored = TimelineFiles.Activate(previous with { Timelines = updated }, old.Id);
                previous = ScriptAssets.Normalize(ClipLinks.Rebase(previous, restored, item));
                rebased.Push((previous, action));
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

    private static ProjectDocument Move(Stack<(ProjectDocument Document, string? Action)> source,
        Stack<(ProjectDocument Document, string? Action)> destination,
        ProjectDocument current)
    {
        if (!source.TryPop(out var project))
        {
            return current;
        }
        destination.Push((current, project.Action));
        return project.Document with { TimelineFiles = current.TimelineFiles, GraphFiles = current.GraphFiles };
    }
}
