using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rigs;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private bool PopulateVariableUses(MenuItem menu, TimelineVariable variable, ProjectDocument snapshot)
    {
        var key = TimelineBlackboard.Key(variable.Id);
        void Add(Guid timeline, string name, TimelineSelection selection, Action reveal)
        {
            var item = WorkbenchMenu.Item("Search", name, () => _ = RunAsync(async () =>
            {
                if (Document.Sequence != snapshot.Sequence || !await SwitchTimelineAsync(timeline))
                {
                    return;
                }
                Window.ShowPanel(WorkbenchPanel.Properties);
                SequenceEditor.Select(selection);
                if (selection.ClipId is { } clip)
                {
                    RevealCard(mainProperties, clip, "Content");
                }
                reveal();
            }));
            menu.Items.Add(item);
        }
        void AddField(Guid timeline, string name, TimelineSelection selection, Guid owner, string field)
        {
            Add(timeline, name, selection, () =>
            {
                RevealCard(mainProperties, owner);
                Dispatcher.UIThread.Post(() =>
                {
                    var action = mainProperties.GetVisualDescendants().OfType<Button>().FirstOrDefault(button =>
                        button.Name == "VariableBinding" && button.Tag is CompositionAddress address &&
                        address.Target == new PropertyReference(owner, field));
                    if (action is not null)
                    {
                        action.IsVisible = true;
                        action.BringIntoView();
                        action.Focus();
                    }
                }, DispatcherPriority.Loaded);
            });
        }
        foreach (var binding in snapshot.Sequence.Blackboard.Bindings.Where(b => b.VariableId == variable.Id))
        {
            var address = binding.Address;
            var id = address.InstancePath.FirstOrDefault(address.Target.ObjectId);
            foreach (var track in snapshot.Sequence.Tracks)
            {
                var cut = track.Transitions.FirstOrDefault(t => t.Effect.Id == id);
                var clip = track.Clips.FirstOrDefault(c => c.Id == id || c.Id == cut?.RightId || c.Generator?.Id == id ||
                    c.Components.Any(x => x.Id == id) || c.Effects.Any(x => x.Id == id));
                var effect = TimelineProperties.Instances(track).FirstOrDefault(item => item.Id == id);
                if (track.Id != id && clip is null && effect is null && track.Components.All(c => c.Id != id))
                {
                    continue;
                }
                var descriptor = CompositionFields(snapshot, [address]).FirstOrDefault();
                var name = descriptor is null ? $"{clip?.Name ?? track.Name} · {address.Target.Property}" :
                    $"{descriptor.Owner} · {CompositionFieldPicker.Label(descriptor)}";
                AddField(snapshot.TimelineId, name, new(track.Id, clip?.Id, effect?.Id, cut?.Id), id, address.Target.Property);
                break;
            }
        }
        Dictionary<Guid, Dictionary<Guid, string>> controllers = [];
        foreach (var (track, clip, suspended, parameterId) in TimelineBlackboardEditor.RigUses(snapshot.Sequence, variable.Id))
        {
            var instance = suspended?.Instance ?? clip.Rig!;
            var name = parameterId.ToString();
            if (instance.AnimationId is { } animation)
            {
                if (!controllers.TryGetValue(animation, out var names))
                {
                    try
                    {
                        names = RigResources.Get<RigAnimator>(snapshot, animation).Parameters.ToDictionary(p => p.Id, p => p.Name);
                    }
                    catch (InvalidDataException)
                    {
                        // Missing controllers still own references that the user must be able to locate.
                        names = [];
                    }
                    controllers.Add(animation, names);
                }
                name = names.GetValueOrDefault(parameterId, name);
            }
            var section = suspended is null ? UiLanguage.Get("RigInput.Title") : UiLanguage.Get("Rig.Saved");
            Add(snapshot.TimelineId, $"{track.Name} / {clip.Name} · {section} / {name}", new(track.Id, clip.Id),
                () => Dispatcher.UIThread.Post(() => RevealRigVariable(clip.Id, parameterId, suspended), DispatcherPriority.Loaded));
        }
        if (variable.IsPublic)
        {
            foreach (var timeline in snapshot.Timelines.Where(t => t.Id != snapshot.TimelineId))
            {
                foreach (var track in timeline.Sequence.Tracks)
                {
                    foreach (var clip in track.Clips.Where(c => c.CompositionId == snapshot.TimelineId))
                    {
                        AddField(timeline.Id, $"{timeline.Name} / {track.Name} / {clip.Name}", new(track.Id, clip.Id), clip.Id, key);
                    }
                }
            }
        }
        return menu.Items.Count > 0;
    }

    private void RevealRigVariable(Guid clipId, Guid parameterId, SuspendedRig? suspended)
    {
        if (SequenceEditor.Selection.ClipId != clipId)
        {
            return;
        }
        if (suspended is not null)
        {
            var recovery = mainProperties.GetVisualDescendants().OfType<RigRecovery>()
                .FirstOrDefault(row => ReferenceEquals(row.Tag, suspended));
            recovery?.BringIntoView();
            recovery?.FindControl<Button>("RestoreRig")?.Focus();
            return;
        }
        var group = mainProperties.GetVisualDescendants().OfType<InspectorSection>()
            .FirstOrDefault(section => section.Name == "RigParameters");
        if (group?.Body is not StackPanel body)
        {
            return;
        }
        group.IsExpanded = true;
        // Expanding the group creates its rows immediately, before the next visual layout pass.
        var field = body.Children.OfType<RigParameterEditor>()
            .FirstOrDefault(row => row.DataContext is RigParameterEditorViewModel input && input.Id == parameterId);
        if (field?.DataContext is RigParameterEditorViewModel parameter)
        {
            parameter.Expanded = true;
            Dispatcher.UIThread.Post(() =>
            {
                field.BringIntoView();
                field.GetVisualDescendants().OfType<ComboBox>().FirstOrDefault(box => box.Name == "RigParameterSource")?.Focus();
            }, DispatcherPriority.Loaded);
        }
    }
}
