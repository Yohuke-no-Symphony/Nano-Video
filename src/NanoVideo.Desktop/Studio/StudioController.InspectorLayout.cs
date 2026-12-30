using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.VisualTree;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private ScriptWorkerClient? inspectorWorker;
    internal long InspectorRequests { get; private set; }
    private string? inspectorBuild;
    private readonly HashSet<(Guid Id, string Type)> defaultForms = [];
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<PinnedInspector,
        HashSet<(Guid Id, string Type)>> pinnedForms = new();

    private void ReleaseInspectorWorker()
    {
        if (inspectorWorker is { } previous)
        {
            inspectorWorker = null;
            inspectorBuild = null;
            _ = previous.DisposeAsync();
        }
    }

    private ScriptWorkerClient InspectorWorker(ProjectScripts build)
    {
        if (inspectorBuild != build.CacheKey)
        {
            ReleaseInspectorWorker();
            inspectorBuild = build.CacheKey;
            inspectorWorker = new();
            inspectorWorker.SetProject(build);
        }
        return inspectorWorker!;
    }

    private void InspectBoundFields(Panel panel, InspectorBinding binding, ScriptComponent? component,
        InspectorButton[] buttons, Action<Panel, ScriptPort, InspectorFieldLayout?> draw,
        Action<InspectorRequest, InspectorPresentation> commit)
    {
        var project = InspectorVersion?.Build;
        var id = binding.Inputs.InstanceId;
        var pin = buildingInspector;
        var standardForms = pin is null ? defaultForms : pinnedForms.GetOrCreateValue(pin);
        var generation = trust.Generation;
        var revision = projectRevision;
        if (project?.Success != true || !trust.IsTrusted)
        {
            LayoutFields(panel, component, binding.Fields, draw, builtinId: id);
            return;
        }
        var requests = new List<InspectorRequest>();
        if (project.Inspectors.Editor(binding.Target, binding.Bases) is { Executable: true } editor)
        {
            requests.Add(binding.Request(editor));
        }
        requests.AddRange(binding.Drawers(project.Inspectors));
        if (requests.Count + buttons.Length == 0)
        {
            LayoutFields(panel, component, binding.Fields, draw, builtinId: id);
            return;
        }
        var root = Column();
        root.Spacing = 5;
        var lifetime = 0;
        InspectorCard? owner = null;
        MenuItem? toggle = null;
        void ToggleForm()
        {
            if (!Current(lifetime))
            {
                return;
            }
            if (!standardForms.Add((id, binding.Target)))
            {
                standardForms.Remove((id, binding.Target));
            }
            _ = Refresh();
        }
        root.DetachedFromVisualTree += (_, _) =>
        {
            lifetime++;
            if (toggle is not null)
            {
                owner?.RemoveMenu(toggle);
                toggle = null;
                owner = null;
            }
        };
        root.AttachedToVisualTree += (_, _) =>
        {
            owner = root.FindAncestorOfType<InspectorCard>();
            if (owner is not null)
            {
                toggle = owner.AddMenu("Properties", "InspectorStandard", ToggleForm);
                toggle.Name = "InspectorRestore";
            }
            _ = Refresh();
        };
        panel.Children.Add(root);

        bool Current(int ticket) => ticket == lifetime && root.IsAttachedToVisualTree() && trust.IsTrusted &&
            trust.Generation == generation && InspectorVersion?.Build.CacheKey == project.CacheKey && projectRevision == revision;

        async Task<InspectorPresentation?> Run(InspectorRequest request, int ticket)
        {
            if (!Current(ticket))
            {
                return null;
            }
            InspectorRequests++;
            var reader = InspectorAssets() is { } pending ? await pending : null;
            if (!Current(ticket))
            {
                return null;
            }
            var response = await InspectorWorker(project).InspectAsync(request, TimeSpan.FromSeconds(5), true,
                log: LogSink("Inspector", id, project.CacheKey), assets: reader);
            if (!Current(ticket))
            {
                return null;
            }
            if (!response.Success || response.Inspector is not { } result)
            {
                throw new InvalidDataException(response.Diagnostics.FirstOrDefault()?.Message ??
                    UiLanguage.Get("InspectorResultInvalid"));
            }
            binding.Validate(request, result, Document);
            return result;
        }

        void Command(Panel container, InspectorRequest request, string label, Dictionary<string, InspectorControl> layout)
        {
            Button button = null!;
            button = Button(label, () => _ = RunAsync(async () =>
            {
                var ticket = lifetime;
                if (!button.IsAttachedToVisualTree() || !button.IsEffectivelyEnabled)
                {
                    return;
                }
                try
                {
                    if (await Run(request, ticket) is { } result && Current(ticket) &&
                        button.IsAttachedToVisualTree() && button.IsEffectivelyEnabled)
                    {
                        if (result.Changes.Keys.Any(key => layout.Values.Any(control => control.ReadOnly &&
                            (control.Key == key || key.StartsWith(control.Key + "/", StringComparison.Ordinal)))))
                        {
                            throw new InvalidDataException(UiLanguage.Get("InspectorResultInvalid"));
                        }
                        if (result.Changes.Count > 0)
                        {
                            commit(request, result);
                        }
                        await ApplyEditorActionsAsync(result.EditorActions);
                    }
                }
                catch (Exception exception)
                {
                    if (Current(ticket))
                    {
                        standardForms.Add((id, binding.Target));
                        await Refresh(exception.Message);
                    }
                }
            }));
            AutomationProperties.SetAutomationId(button, "InspectorAction-" + request.Action);
            container.Children.Add(button);
        }

        async Task Refresh(string? error = null)
        {
            var ticket = ++lifetime;
            var standard = standardForms.Contains((id, binding.Target));
            var layout = new Dictionary<string, InspectorControl>();
            var order = new List<string>();
            var actions = new List<(InspectorRequest Request, string Label)>();
            if (!standard)
            {
                try
                {
                    foreach (var request in requests)
                    {
                        var result = await Run(request, ticket);
                        if (result is null)
                        {
                            return;
                        }
                        foreach (var control in result.Controls)
                        {
                            if (control.IsButton)
                            {
                                actions.Add((request with { Action = control.Key }, control.Label!));
                            }
                            else
                            {
                                if (request.Field is null)
                                {
                                    order.Add(control.Key);
                                }
                                layout[control.Key] = layout.TryGetValue(control.Key, out var previousControl)
                                    ? control with
                                    {
                                        Label = control.Label ?? previousControl.Label,
                                        Group = control.Group ?? previousControl.Group,
                                        HorizontalGroup = control.HorizontalGroup ?? previousControl.HorizontalGroup,
                                        ReadOnly = control.ReadOnly || previousControl.ReadOnly
                                    } : control;
                            }
                        }
                    }
                }
                catch (Exception exception)
                {
                    error = exception.Message;
                    standard = true;
                    layout.Clear();
                    order.Clear();
                    actions.Clear();
                }
            }
            if (!Current(ticket))
            {
                return;
            }
            if (error is not null)
            {
                standardForms.Add((id, binding.Target));
            }
            if (toggle is not null)
            {
                UiLanguage.Bind(toggle, MenuItem.HeaderProperty, standard ? "InspectorCustom" : "InspectorStandard");
            }
            var previous = buildingInspector;
            buildingInspector = pin;
            try
            {
                root.Children.Clear();
                var groups = actions.ToLookup(action => action.Request.Field);
                void DrawCommands(Panel container, string? key)
                {
                    foreach (var action in groups[key])
                    {
                        Command(container, action.Request, action.Label, layout);
                    }
                }
                LayoutFields(root, component, binding.Fields, draw, new(layout, order, DrawCommands), id);
                if (error is not null)
                {
                    root.Children.Add(InspectorRow.Description(error));
                }
                DrawCommands(root, null);
                if (!standard)
                {
                    foreach (var button in buttons)
                    {
                        Command(root, binding.Request(null, action: button.Member, buttonSource: component!.ScriptId),
                            button.Label, layout);
                    }
                }
            }
            finally
            {
                buildingInspector = previous;
            }
        }
    }

    private void LayoutFields(Panel panel, ScriptComponent? component, ScriptPort[] fields,
        Action<Panel, ScriptPort, InspectorFieldLayout?> draw, InspectorFieldLayout? form = null, Guid builtinId = default)
    {
        var layout = form?.Controls;
        if (form?.Order is { Count: > 0 } order && fields.Length > 1)
        {
            var scope = fields.ToDictionary(field => field.Id);
            var explicitFields = order.Where(scope.ContainsKey).ToArray();
            fields = explicitFields.Select(key => scope[key]).Concat(fields.Where(field =>
                !explicitFields.Contains(field.Id))).ToArray();
        }
        var rows = fields.Select(field =>
        {
            var item = layout?.GetValueOrDefault(field.Id);
            return item is null ? field : field with
            {
                Name = item.Label ?? field.Name, Group = item.Group ?? field.Group,
                HorizontalGroup = item.HorizontalGroup ?? field.HorizontalGroup
            };
        }).Where(field => component is null || ComponentValues.Matches(component, field.ShowIf, fields));
        foreach (var group in rows.GroupBy(port => port.Group))
        {
            if (group.Key is { Length: > 0 } name)
            {
                ComponentGroup(panel, component?.Id ?? builtinId, "in/" + group.First().Id + "/" + name, name,
                    body => DrawFields(body, group));
            }
            else
            {
                DrawFields(panel, group);
            }
        }

        void DrawFields(Panel body, IEnumerable<ScriptPort> group)
        {
            var horizontal = new Dictionary<string, Grid>();
            foreach (var field in group)
            {
                var parent = body;
                if (field.HorizontalGroup is { } line)
                {
                    if (!horizontal.TryGetValue(line, out var row))
                    {
                        row = new Grid { ColumnSpacing = 6 };
                        horizontal.Add(line, row);
                        body.Children.Add(row);
                    }
                    var cell = Column();
                    Grid.SetColumn(cell, row.ColumnDefinitions.Count);
                    row.ColumnDefinitions.Add(new(GridLength.Star));
                    row.Children.Add(cell);
                    parent = cell;
                }
                if (layout?.GetValueOrDefault(field.Id)?.ReadOnly == true ||
                    component is not null && !ComponentValues.Matches(component, field.EnableIf, fields))
                {
                    var disabled = Column();
                    disabled.IsEnabled = false;
                    parent.Children.Add(disabled);
                    parent = disabled;
                }
                draw(parent, field, form);
                form?.DrawCommands(parent, field.Id);
            }
        }
    }
}
