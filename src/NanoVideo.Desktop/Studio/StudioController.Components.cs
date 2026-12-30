using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;
using NanoVideo.Timeline;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    internal IEnumerable<ComponentSchema> CurrentComponents =>
        (KeepRunningVersion ? workingVersion : currentVersion)?.Build.Components.Values ?? [];

    internal ScriptComponentRules ScriptRules => new(CurrentComponents);

    private bool CanAttachComponent() =>
        SequenceEditor.SelectedClips.Count <= 1 && CanEditOwner(SequenceEditor.Selection);

    private bool CanEditOwner(TimelineSelection selection) =>
        selection.MarkerId is null && Document.Sequence.Tracks.FirstOrDefault(t => t.Id == selection.TrackId) is { } track &&
        !TimelineProperties.IsLocked(Document.Sequence, track) &&
        (selection.ClipId is null || track.Clips.Any(c => c.Id == selection.ClipId));

    private void AttachComponent(Guid scriptId, TimelineSelection selection, PinnedInspector? pin = null)
    {
        if (!CanEditOwner(selection) || pin is null && SequenceEditor.SelectedClips.Count > 1)
        {
            throw new InvalidOperationException(UiLanguage.Get("ComponentTarget"));
        }
        if (!CurrentComponents.Any(schema => schema.ScriptId == scriptId) || EditableScript(scriptId) is not { Missing: false })
        {
            throw new InvalidOperationException(UiLanguage.Get("ScriptComponentMissing"));
        }
        var component = new ScriptComponent(Guid.NewGuid(), scriptId);
        var owner = selection.ClipId ?? selection.TrackId!.Value;
        SequenceEditor.Commit(s => ScriptRules.Attach(s, owner, component));
        ShowComponent(component.Id, pin);
    }

    private void ShowComponent(Guid id, PinnedInspector? pin = null)
    {
        if (pin is null)
        {
            if (inspectedAssets.Length != 0 || selectedNode.HasValue)
            {
                inspectedAssets = [];
                editor.ClearSelection();
                InspectSelection();
            }
            Window.ShowPanel(WorkbenchPanel.Properties);
        }
        RevealCard(pin?.Fields ?? mainProperties, id);
    }

    private void InspectComponents(Track track, Clip? clip)
    {
        var list = clip?.Components ?? track.Components;
        if (list.Length == 0)
        {
            return;
        }
        var owner = clip?.Id ?? track.Id;
        var choices = CurrentComponents.OrderBy(schema => schema.MenuPath).ToArray();
        var seen = new Dictionary<Guid, int>();
        foreach (var component in list)
        {
            var script = EditableScript(component.ScriptId);
            var schema = choices.FirstOrDefault(item => item.ScriptId == component.ScriptId);
            var title = schema?.MenuPath.Split('/').Last().Trim() ?? script?.Label ?? UiLanguage.Get("Missing");
            var number = seen[component.ScriptId] = seen.GetValueOrDefault(component.ScriptId) + 1;
            if (number > 1)
            {
                title += $" · {number}";
            }
            void Change(Func<ScriptComponent, ScriptComponent> edit) =>
                SequenceEditor.Commit(s => ComponentEdits.Change(s, owner, component.Id, edit));
            var primary = schema?.InspectorInputs.FirstOrDefault(port => port.ComponentDefault.HasValue &&
                !component.Music.ContainsKey(port.Id));
            var summary = schema is null ? UiLanguage.Get("Missing") :
                primary is null ? script?.Label ?? "" :
                $"{primary.Name} · {component.Parameters.GetValueOrDefault(primary.Id, primary.ComponentDefault!.Value)}";
            var card = AddCard(component.Id, "Script", "Code", title, summary, () =>
            {
                var fields = properties;
                var target = ComponentReference(Document, track, clip, component).Field;
                var scripts = choices.Where(choice => EditableScript(choice.ScriptId) is { Missing: false })
                    .Select(choice => ((Guid?)choice.ScriptId, Path.GetFileName(choice.Path))).ToArray();
                fields.Children.Add(new InspectorRow(UiLanguage.Resource("ProjectScript"),
                    ReferencePicker(target, scripts, component.ScriptId, "ComponentScript")));
                if (schema is null || component.MissingDependency)
                {
                    fields.Children.Add(InspectorRow.Description(UiLanguage.Resource(schema is null
                        ? "ScriptComponentMissing" : "ComponentNeedContent")));
                }
                if (schema is not null)
                {
                    InspectComponentFields(fields, clip, component, schema, Change);
                }
            });
            ToggleCard(card, component.Enabled, value =>
                SequenceEditor.Commit(s => ScriptRules.Enable(s, owner, component.Id, value)));
            var open = WorkbenchIcon.Button("Code", "ComponentOpen", () => _ = RunAsync(() => OpenCodeAsync(component.ScriptId)));
            open.IsEnabled = script is { Missing: false };
            ToolTip.SetTip(open, script?.Path ?? title);
            card.AddAction(open);
            AddInspectorMenu(card, "Trash", "ComponentRemove", () => _ = RunAsync(() =>
            {
                SequenceEditor.Commit(s => ScriptRules.Remove(s, owner, component.Id));
                return Task.CompletedTask;
            }), !TimelineProperties.IsLocked(Document.Sequence, track));
            if (list.Length > 1)
            {
                SortCard(card, owner, null, []);
            }
        }
    }

    private IEnumerable<DriverSource> ComponentOutputs(ProjectDocument? document = null)
    {
        var schemas = CurrentComponents.ToDictionary(c => c.ScriptId);
        foreach (var track in (document ?? Document).Sequence.Tracks)
        {
            foreach (var item in Outputs(track.Name, track.Components))
            {
                yield return item;
            }
            foreach (var clip in track.Clips)
            {
                foreach (var effect in clip.Effects.Where(e => e.Role is EffectRole.PropertyGraph or EffectRole.ScriptMachine))
                {
                    if ((document ?? Document).Graphs.FirstOrDefault(g => g.Id == effect.GraphId) is not { } graph)
                    {
                        continue;
                    }
                    foreach (var output in Subgraphs.Ports(graph).Where(p => p.IsOutput))
                    {
                        yield return new($"{track.Name} / {clip.Name} · {graph.Name} / {output.Name}",
                            LogicGraphs.Width(output.Type), null, effect.Id, output.Id);
                    }
                }
                foreach (var item in Outputs($"{track.Name} / {clip.Name}", clip.Components))
                {
                    yield return item;
                }
            }
        }

        IEnumerable<DriverSource> Outputs(string owner, ScriptComponent[] components)
        {
            var seen = new Dictionary<Guid, int>();
            foreach (var component in components)
            {
                if (!schemas.TryGetValue(component.ScriptId, out var schema))
                {
                    continue;
                }
                var instance = seen[component.ScriptId] = seen.GetValueOrDefault(component.ScriptId) + 1;
                var name = schema.MenuPath + (instance > 1 ? $" · {instance}" : "");
                foreach (var port in schema.Outputs)
                {
                    var dimensions = port.Type switch { "Vector2" => 2, "Vector3" => 3, "Color" => 4, _ => 1 };
                    yield return new($"{owner} · {name} / {port.Name}", dimensions, null, component.Id, port.Id);
                }
            }
        }
    }
}
