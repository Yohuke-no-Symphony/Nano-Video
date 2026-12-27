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
        return project;
    }
}
