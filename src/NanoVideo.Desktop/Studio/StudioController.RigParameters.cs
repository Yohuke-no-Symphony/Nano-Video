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

        var sections = Sections;
        var key = (clip.Id, Name: $"rig-input/{id:N}");
        var body = new StackPanel { Spacing = 4 };
        var group = new InspectorSection(UiLanguage.Resource("RigInput.Title"), body,
            expanded: sections.GetValueOrDefault(key, true)) { Name = "RigParameters" };
        var rows = new List<(RigParameterEditorViewModel Model, Func<RigParameterEditor> Create)>();
        DriverSource[]? board = null;
        DriverSource[]? outputs = null;
        var bindings = instance.Parameters.ToLookup(b => b.ParameterId);
        foreach (var parameter in controller.Parameters)
        {
            Add(parameter, bindings[parameter.Id].FirstOrDefault(), false);
        }
        var declared = controller.Parameters.Select(p => p.Id).ToHashSet();
        foreach (var unknown in instance.Parameters.Where(b => !declared.Contains(b.ParameterId)))
        {
            Add(new(unknown.ParameterId, unknown.ParameterId.ToString(), RigParameterKind.Float), unknown, true);
        }

        var warnings = new TextBlock { Classes = { "validationError" } };
        group.ExpansionChanged += expanded =>
        {
            sections[key] = expanded;
            Show(expanded);
        };
        Show(group.IsExpanded);
        properties.Children.Add(group);
        properties.Children.Add(warnings);

        DriverSource[] Blackboard() => board ??= Document.Sequence.Blackboard.Variables
            .Where(v => v.Kind is BlackboardKind.Boolean or BlackboardKind.Enum or BlackboardKind.Number)
            .Select(v => new DriverSource(v.Name, 1, ControllerId: v.Id) { ScalarDefault = v.DefaultValue.Value?.X }).ToArray();

        DriverSource[] Outputs()
        {
            if (outputs is null)
            {
                var scripts = ProjectReferences.Components(Document.Sequence).Select(c => c.Id).ToHashSet();
                outputs = ComponentOutputs().Where(s => s.Channels == 1 && s.ControllerId is { } source &&
                    scripts.Contains(source)).ToArray();
            }
            return outputs;
        }

        void Show(bool expanded)
        {
            warnings.IsVisible = !expanded && rows.Any(row => row.Model.HasDiagnostic);
            if (!expanded)
            {
                if (warnings.IsVisible)
                {
                    UiLanguage.Bind(warnings, TextBlock.TextProperty, () => string.Join("\n", rows
                        .Select(row => row.Model).Where(model => model.HasDiagnostic)
                        .Select(model => $"{model.Title} · {model.Diagnostic}")));
                }
                body.Children.Clear();
                return;
            }
            foreach (var (model, create) in rows)
            {
                var editor = create();
                FollowPlayhead(editor, () => model.Refresh(pipeline?.RigFrameAt(clip.Id, SequenceEditor.Now)?
                    .Parameters.GetValueOrDefault(model.Id)));
                body.Children.Add(editor);
            }
        }

        double Clock()
        {
            var source = Math.Max(0, clip.SourceTime(SequenceEditor.Now));
            return instance.Loop ? source % controller.Duration : Math.Min(source, controller.Duration);
        }

        void Add(RigParameter parameter, RigParameterBinding? initial, bool orphan)
        {
            var parameterKey = (clip.Id, $"{key.Name}/{parameter.Id:N}");
            Action? final = null;
            var dragging = false;
            var model = new RigParameterEditorViewModel(parameter, initial, Blackboard, Outputs, Clock, Change, orphan)
            {
                FrameRate = Document.FrameRate,
                Expanded = sections.GetValueOrDefault(parameterKey),
                RememberExpansion = expanded => sections[parameterKey] = expanded
            };
            rows.Add((model, Create));

            RigParameterEditor Create()
            {
                RigParameterBinding? original = null;
                var index = -1;
                return new()
                {
                    DataContext = model,
                    IsEnabled = !locked,
                    BeginDrag = () =>
                    {
                        original = model.Binding;
                        index = model.KeyIndex;
                        dragging = true;
                        BeginNumberDrag();
                    },
                    EndDrag = commit =>
                    {
                        dragging = false;
                        if (!commit)
                        {
                            model.Restore(original, index);
                        }
                        FinishNumberDrag(commit ? final : null);
                        final = null;
                    }
                };
            }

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
