using Avalonia.Controls;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rigs;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private void InspectRigParameters(Clip clip, RigInstance instance, bool locked)
    {
        if (instance.AnimationId is not { } id ||
            Document.Resources.FirstOrDefault(r => r.Id == id && RigResources.IsAnimator(r)) is not { } resource)
        {
            return;
        }
        RigAnimator controller;
        try
        {
            controller = RigResources.Read<RigAnimator>(resource);
        }
        catch (InvalidDataException ex)
        {
            properties.Children.Add(InspectorRow.Description(ex.Message));
            return;
        }
        if (controller.Parameters.Length == 0 && instance.Parameters.Length == 0)
        {
            return;
        }
        var board = Document.Sequence.Blackboard.Variables
            .Where(v => v.Kind is BlackboardKind.Boolean or BlackboardKind.Enum or BlackboardKind.Number)
            .Select(v => new DriverSource(v.Name, 1, ControllerId: v.Id)).ToArray();
        var scripts = ProjectReferences.Components(Document.Sequence).Select(c => c.Id).ToHashSet();
        var outputs = ComponentOutputs().Where(s => s.Channels == 1 && s.ControllerId is { } source &&
            scripts.Contains(source)).ToArray();
        var body = new StackPanel { Spacing = 8 };
        foreach (var parameter in controller.Parameters)
        {
            Add(parameter, instance.Parameters.FirstOrDefault(b => b.ParameterId == parameter.Id), false);
        }
        foreach (var unknown in instance.Parameters.Where(b => controller.Parameters.All(p => p.Id != b.ParameterId)))
        {
            Add(new(unknown.ParameterId, unknown.ParameterId.ToString(), RigParameterKind.Float), unknown, true);
        }
        properties.Children.Add(new InspectorSection(UiLanguage.Resource("RigInput.Title"), body, expanded: true)
        {
            IsEnabled = !locked
        });

        double Clock()
        {
            var source = Math.Max(0, clip.SourceTime(SequenceEditor.Now));
            return instance.Loop ? source % controller.Duration : Math.Min(source, controller.Duration);
        }

        void Add(RigParameter parameter, RigParameterBinding? initial, bool orphan)
        {
            Action? final = null;
            var dragging = false;
            var model = new RigParameterEditorViewModel(parameter, initial, board, outputs, Clock, Change, orphan)
            {
                FrameRate = Document.FrameRate
            };
            var editor = new RigParameterEditor
            {
                DataContext = model,
                BeginDrag = () =>
                {
                    dragging = true;
                    BeginNumberDrag();
                },
                EndDrag = commit =>
                {
                    dragging = false;
                    FinishNumberDrag(commit ? final : null);
                    final = null;
                }
            };
            FollowPlayhead(editor, () => model.Refresh(pipeline?.RigFrameAt(clip.Id, SequenceEditor.Now)?
                .Parameters.GetValueOrDefault(parameter.Id)));
            body.Children.Add(editor);

            void Change(RigParameterBinding? binding)
            {
                if (locked)
                {
                    return;
                }
                void Commit() => SequenceEditor.Commit(sequence => TimelineProperties.ChangeClip(sequence, clip.Id, current =>
                {
                    if (current.Rig is not { } rig || rig.AnimationId != id)
                    {
                        throw ReferenceChanged();
                    }
                    var kept = rig.Parameters.Where(b => b.ParameterId != parameter.Id);
                    RigParameterBinding[] updated = binding is null ? [.. kept] : [.. kept, binding];
                    return current with { Rig = rig with { Parameters = updated } };
                }));
                if (dragging)
                {
                    final = Commit;
                    SequenceEditor.PreviewField(Commit);
                }
                else
                {
                    Commit();
                }
            }
        }
    }
}
