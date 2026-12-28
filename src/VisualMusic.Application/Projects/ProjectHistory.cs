using VisualMusic.Core.Projects;

namespace VisualMusic.Application.Projects;

public sealed class ProjectHistory
{
    private readonly Stack<ProjectDocument> undo = new();
    private readonly Stack<ProjectDocument> redo = new();

    public void Record(ProjectDocument previous)
    {
        undo.Push(previous);
        redo.Clear();
    }

    // 切回时间轴时只恢复该视频的历史，避免旧快照把其他视频和共享脚本回滚。
    public void Rebase(ProjectDocument current)
    {
        RebaseStack(undo);
        RebaseStack(redo);

        void RebaseStack(Stack<ProjectDocument> stack)
        {
            var previous = stack.ToArray();
            stack.Clear();
            foreach (var item in previous.Reverse())
            {
                if (item.TimelineId != current.TimelineId || item.Timelines.Length == 0)
                {
                    continue;
                }
                var old = TimelineFiles.Capture(item).Timelines.Single(t => t.Id == item.TimelineId);
                var assets = current.Assets.Select(asset => asset.Id).ToHashSet();
                if (old.MasterId is { } master && !assets.Contains(master) ||
                    ProjectReferences.Media(old.Sequence).Any(id => !assets.Contains(id)) ||
                    ProjectReferences.Effects(old.Sequence).Any(effect => item.Graphs.Any(g => g.Id == effect.GraphId)
                        && current.Graphs.All(g => g.Id != effect.GraphId)))
                {
                    continue;
                }
                var updated = current.Timelines.Select(t => t.Id == old.Id ? old with { Name = t.Name, Path = t.Path } : t).ToArray();
                var restored = TimelineFiles.Activate(current with { Timelines = updated }, old.Id);
                stack.Push(ScriptAssets.Normalize(restored));
            }
        }
    }

    public ProjectDocument Undo(ProjectDocument current) => Move(undo, redo, current);
    public ProjectDocument Redo(ProjectDocument current) => Move(redo, undo, current);

    private static ProjectDocument Move(Stack<ProjectDocument> source, Stack<ProjectDocument> destination,
        ProjectDocument current)
    {
        if (!source.TryPop(out var project))
        {
            return current;
        }
        destination.Push(current);
        return project with { TimelineFiles = current.TimelineFiles, GraphFiles = current.GraphFiles };
    }
}
