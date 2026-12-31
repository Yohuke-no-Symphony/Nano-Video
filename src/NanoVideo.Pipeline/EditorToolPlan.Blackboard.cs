using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Graph;
using NanoVideo.Scripting;
using NanoVideo.Timeline;

namespace NanoVideo.Pipeline;

internal sealed partial class EditorToolPlan
{
    private static TimelineSequence EditBlackboard(ProjectDocument document, EditorBlackboardEdit edit)
    {
        var id = edit.VariableId;
        switch (edit.Operation)
        {
            case EditorBlackboardOperation.Add:
                return TimelineBlackboardEditor.Add(document, edit.Variable!);
            case EditorBlackboardOperation.Update:
                return TimelineBlackboardEditor.Update(document, edit.Variable!, edit.Index);
            case EditorBlackboardOperation.Remove:
                return TimelineBlackboardEditor.Remove(document, id);
            case EditorBlackboardOperation.Bind:
                return TimelineBlackboardEditor.Bind(document, id, edit.Address!, BindingField(document, edit.Address!));
            case EditorBlackboardOperation.Unbind:
                if (!document.Sequence.Blackboard.Bindings.Any(b => b.VariableId == id && b.Address == edit.Address))
                {
                    throw Invalid(id);
                }
                return TimelineBlackboardEditor.Unbind(document, edit.Address!);
            case EditorBlackboardOperation.SetInput:
                return TimelineBlackboardEditor.SetInput(document, edit.ClipId!.Value, id, edit.Value);
            default:
                throw Invalid(edit.Operation);
        }
    }

    private static CompositionField BindingField(ProjectDocument document, CompositionAddress address)
    {
        var current = document;
        foreach (var id in address.InstancePath)
        {
            var owner = current.Sequence.Tracks.SingleOrDefault(track => track.Clips.Any(clip => clip.Id == id))
                ?? throw Invalid(id);
            RequireEditable(current.Sequence, owner);
            current = CompositionGraph.Resolve(current, owner.Clips.Single(clip => clip.Id == id));
        }
        var target = address.Target;
        var track = current.Sequence.Tracks.SingleOrDefault(item => item.Id == target.ObjectId ||
            item.Clips.Any(clip => clip.Id == target.ObjectId || clip.Components.Any(c => c.Id == target.ObjectId)) ||
            item.Components.Any(c => c.Id == target.ObjectId) || TimelineProperties.Instances(item).Any(e => e.Id == target.ObjectId))
            ?? throw Invalid(target);
        RequireEditable(current.Sequence, track);
        if (ProjectReferences.Components(current.Sequence).FirstOrDefault(c => c.Id == target.ObjectId) is { } component)
        {
            var script = document.Scripts.FirstOrDefault(s => s.Id == component.ScriptId && !s.Missing) ?? throw Invalid(target);
            var schema = ScriptLanguage.Analyze(script.Source);
            var port = ComponentValues.Expand(schema.Ports, component.Fields).FirstOrDefault(p => p.Id == target.Property);
            if (!schema.IsComponent || port is null || ComponentBlackboard.Field(component, port, current) is not { } field)
            {
                throw Invalid(target);
            }
            return field with { Address = address };
        }
        return CompositionProperties.Fields(current, filter: [new(target)], preset: id =>
            GraphPresets.All.FirstOrDefault(graph => graph.Id == id)).FirstOrDefault() is { } property
            ? property with { Address = address } : throw Invalid(target);
    }
}
