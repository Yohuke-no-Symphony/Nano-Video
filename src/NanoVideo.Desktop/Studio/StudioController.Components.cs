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
    private readonly HashSet<Guid> collapsedComponents = [];

    internal IEnumerable<ComponentSchema> CurrentComponents =>
        (KeepRunningVersion ? workingVersion : currentVersion)?.Build.Components.Values ?? [];

    internal ScriptComponentRules ScriptRules => new(CurrentComponents);

    private bool CanAttachComponent() =>
        SequenceEditor.SelectedClips.Count <= 1 && CanEditOwner(SequenceEditor.Selection);

    private bool CanEditOwner(TimelineSelection selection) =>
        selection.MarkerId is null && Document.Sequence.Tracks.FirstOrDefault(t => t.Id == selection.TrackId) is { } track &&
        !TimelineProperties.IsLocked(Document.Sequence, track) &&
        (selection.ClipId is null || track.Clips.Any(c => c.Id == selection.ClipId));

    private void AttachComponent(Guid scriptId, TimelineSelection selection, bool pinned = false)
    {
        if (!CanEditOwner(selection) || !pinned && SequenceEditor.SelectedClips.Count > 1)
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
        if (!pinned)
        {
            ShowComponent(component.Id);
        }
    }

    private void ShowComponent(Guid id)
    {
        inspectedAssets = [];
        if (selectedNode.HasValue)
        {
            editor.ClearSelection();
        }
        collapsedComponents.Remove(id);
        inspectorSection = WorkbenchPanel.Effects;
        RefreshEffects();
        var panel = Window.Workbench.IsVisible(inspectorSection) ? inspectorSection : WorkbenchPanel.Properties;
        Window.ShowPanel(panel);
        InspectSelection();
        Dispatcher.UIThread.Post(() =>
        {
            var header = mainEffects.Children.FirstOrDefault(child => child.Tag is Guid key && key == id);
            header?.BringIntoView();
        }, DispatcherPriority.Loaded);
    }

    private void InspectComponents(Track track, Clip? clip)
    {
        var choices = CurrentComponents.OrderBy(schema => schema.MenuPath).ToArray();
        var rules = new ScriptComponentRules(choices);
        var list = clip?.Components ?? track.Components;
        if (clip is null && list.Length == 0 && choices.Length == 0)
        {
            return;
        }
        var selection = new TimelineSelection(track.Id, clip?.Id);
        var pinned = buildingInspector is not null;
        var canEdit = CanEditOwner(selection) && (pinned || SequenceEditor.SelectedClips.Count <= 1);
        var owner = clip?.Id ?? track.Id;
        if (clip is not null || choices.Length != 0)
        {
            var menu = new MenuFlyout();
            if (clip is not null)
            {
                AddBuiltInComponents(menu, track, clip);
                if (choices.Length != 0)
                {
                    menu.Items.Add(new Separator());
                }
            }
            foreach (var schema in choices)
            {
                var reason = rules.AttachmentError(Document.Sequence, owner, schema.ScriptId);
                var option = WorkbenchMenu.Item("Code", schema.MenuPath, () => _ = RunAsync(() =>
                {
                    AttachComponent(schema.ScriptId, selection, pinned);
                    return Task.CompletedTask;
                }), reason is null && EditableScript(schema.ScriptId) is { Missing: false });
                if (reason is not null)
                {
                    ToolTip.SetTip(option, reason);
                }
                menu.Items.Add(option);
            }
            effects.Children.Add(new Button
            {
                Name = "ComponentAdd", Content = WorkbenchIcon.Caption("Plus", UiLanguage.Resource("ComponentAdd")),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center,
                IsEnabled = canEdit, Flyout = menu
            });
        }

        var seen = new Dictionary<Guid, int>();
        foreach (var component in list)
        {
            var script = EditableScript(component.ScriptId);
            var schema = choices.FirstOrDefault(item => item.ScriptId == component.ScriptId);
            var title = schema?.MenuPath ?? script?.Label ?? UiLanguage.Get("Missing");
            var number = seen[component.ScriptId] = seen.GetValueOrDefault(component.ScriptId) + 1;
            if (number > 1)
            {
                title += $" · {number}";
            }
            void Change(Func<ScriptComponent, ScriptComponent> edit) =>
                SequenceEditor.Commit(s => ComponentEdits.Change(s, owner, component.Id, edit));
            var fields = Column();
            fields.Spacing = 5;
            fields.Margin = new(4, 0, 0, 6);
            fields.IsVisible = !collapsedComponents.Contains(component.Id);
            fields.IsEnabled = canEdit;
            var heading = Label(title, 12);
            heading.TextTrimming = TextTrimming.CharacterEllipsis;
            heading.TextWrapping = TextWrapping.NoWrap;
            var toggle = new CheckBox
            {
                Content = heading, Name = "ComponentEnabled", IsChecked = component.Enabled, IsEnabled = canEdit,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            ToolTip.SetTip(toggle, script?.Path ?? title);
            toggle.Click += (_, _) => _ = RunAsync(() =>
            {
                try
                {
                    SequenceEditor.Commit(s => ScriptRules.Enable(s, owner, component.Id, toggle.IsChecked == true));
                }
                catch
                {
                    toggle.IsChecked = component.Enabled;
                    throw;
                }
                return Task.CompletedTask;
            });
            var expand = WorkbenchIcon.Button(fields.IsVisible ? "ChevronDown" : "ChevronRight", "ComponentExpand", () =>
            {
                fields.IsVisible = !fields.IsVisible;
                if (fields.IsVisible)
                {
                    collapsedComponents.Remove(component.Id);
                }
                else
                {
                    collapsedComponents.Add(component.Id);
                }
            });
            fields.PropertyChanged += (_, e) =>
            {
                if (e.Property == Visual.IsVisibleProperty && expand.Content is WorkbenchIcon icon)
                {
                    icon.Kind = fields.IsVisible ? "ChevronDown" : "ChevronRight";
                }
            };
            var open = WorkbenchIcon.Button("Code", "ComponentOpen", () => _ = RunAsync(() => OpenCodeAsync(component.ScriptId)));
            open.IsEnabled = script is { Missing: false };
            var remove = WorkbenchIcon.Button("Close", "ComponentRemove", () => _ = RunAsync(() =>
            {
                SequenceEditor.Commit(s => ScriptRules.Remove(s, owner, component.Id));
                return Task.CompletedTask;
            }));
            remove.Name = "ComponentRemove";
            remove.IsEnabled = canEdit;
            var header = new Grid
            {
                Tag = component.Id, ColumnDefinitions = new("Auto,*,Auto,Auto"),
                Children = { expand, toggle, open, remove }
            };
            Grid.SetColumn(toggle, 1);
            Grid.SetColumn(open, 2);
            Grid.SetColumn(remove, 3);
            AutomationProperties.SetAutomationId(header, $"Component-{component.Id:N}");
            effects.Children.Add(header);
            effects.Children.Add(fields);
            if (schema is null)
            {
                fields.Children.Add(InspectorRow.Description(UiLanguage.Resource("ScriptComponentMissing")));
                continue;
            }
            var target = ComponentReference(Document, track, clip, component).Field;
            var scripts = choices.Where(choice => EditableScript(choice.ScriptId) is { Missing: false })
                .Select(choice => ((Guid?)choice.ScriptId, Path.GetFileName(choice.Path))).ToArray();
            fields.Children.Add(new InspectorRow(UiLanguage.Resource("ProjectScript"),
                ReferencePicker(target, scripts, component.ScriptId, "ComponentScript")));
            InspectComponentFields(fields, clip, component, schema, Change);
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
                    var dimensions = port.Type switch { "Vector2" => 2, "Color" => 4, _ => 1 };
                    yield return new($"{owner} · {name} / {port.Name}", dimensions, null, component.Id, port.Id);
                }
            }
        }
    }
}
