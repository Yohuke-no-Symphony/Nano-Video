using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Scripting;

/// <summary>Builds a reviewed timeline proposal in call order. Variable IDs can be reused in later edits.</summary>
public sealed class EditorBlackboardEdits
{
    private readonly List<EditorBlackboardEdit> edits = [];

    internal EditorBlackboardEdits()
    {
    }

    public void Add(TimelineVariable variable) =>
        edits.Add(new(EditorBlackboardOperation.Add, variable.Id) { Variable = variable });

    public void Update(TimelineVariable variable, int? index = null) =>
        edits.Add(new(EditorBlackboardOperation.Update, variable.Id) { Variable = variable, Index = index });

    public void Remove(Guid id) => edits.Add(new(EditorBlackboardOperation.Remove, id));

    public void Bind(Guid id, CompositionAddress address) =>
        edits.Add(new(EditorBlackboardOperation.Bind, id) { Address = address });

    public void Unbind(Guid id, CompositionAddress address) =>
        edits.Add(new(EditorBlackboardOperation.Unbind, id) { Address = address });

    /// <summary>Pass null to restore the child's default on this clip.</summary>
    public void SetInput(Guid clipId, Guid id, BlackboardValue? value) =>
        edits.Add(new(EditorBlackboardOperation.SetInput, id) { ClipId = clipId, Value = value });

    internal EditorBlackboardEdit[] Snapshot() => [.. edits];
}
