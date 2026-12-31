using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private bool PopulateVariableUses(MenuItem menu, TimelineVariable variable, ProjectDocument snapshot)
    {
        var key = TimelineBlackboard.Key(variable.Id);
        void Add(Guid timeline, string name, TimelineSelection selection, Guid owner, string field)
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
            }));
            menu.Items.Add(item);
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
                Add(snapshot.TimelineId, name, new(track.Id, clip?.Id, effect?.Id, cut?.Id), id, address.Target.Property);
                break;
            }
        }
        if (variable.IsPublic)
        {
            foreach (var timeline in snapshot.Timelines.Where(t => t.Id != snapshot.TimelineId))
            {
                foreach (var track in timeline.Sequence.Tracks)
                {
                    foreach (var clip in track.Clips.Where(c => c.CompositionId == snapshot.TimelineId))
                    {
                        Add(timeline.Id, $"{timeline.Name} / {track.Name} / {clip.Name}", new(track.Id, clip.Id), clip.Id, key);
                    }
                }
            }
        }
        return menu.Items.Count > 0;
    }
}
