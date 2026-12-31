using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;
using NanoVideo.Timeline;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private readonly Dictionary<(Guid Component, string Key), bool> componentSections = [];
    private readonly ConditionalWeakTable<PinnedInspector, Dictionary<(Guid Component, string Key), bool>> pinnedSections = new();
    private Dictionary<(Guid Component, string Key), bool> Sections =>
        buildingInspector is { } pin ? pinnedSections.GetOrCreateValue(pin) : componentSections;

    private void ComponentGroup(Panel parent, Guid id, string key, UiLabel title, Action<Panel> populate)
    {
        var body = Column();
        body.Spacing = 5;
        var pin = buildingInspector;
        var sections = Sections;
        var group = new InspectorSection(title, body, expanded: sections.GetValueOrDefault((id, key), true));
        group.ExpansionChanged += Show;
        Show(group.IsExpanded);
        parent.Children.Add(group);

        void Show(bool open)
        {
            sections[(id, key)] = open;
            body.Children.Clear();
            if (!open)
            {
                return;
            }
            var previous = buildingInspector;
            buildingInspector = pin;
            try
            {
                populate(body);
            }
            finally
            {
                buildingInspector = previous;
            }
        }
    }

    private void InspectComponentFields(Panel panel, Clip? clip, ScriptComponent component, ComponentSchema schema,
        Action<Func<ScriptComponent, ScriptComponent>> change)
    {
        var owner = clip?.Id ?? Document.Sequence.Tracks.First(track => track.Components.Any(c => c.Id == component.Id)).Id;
        var binding = InspectorBinding.ForScript(schema, component, owner);
        if (binding.HasIncompatibleInputs(component))
        {
            panel.Children.Add(InspectorRow.Description(UiLanguage.Resource("ComponentSchemaChanged")));
        }
        InspectBoundFields(panel, binding, component, schema.Buttons,
            (target, field, layout) => RenderScriptField(target, clip, component, field, change, layout),
            (request, result) => change(current => binding.Apply(current, request, result, Document)));
        foreach (var group in schema.InspectorOutputs.GroupBy(port => port.Group))
        {
            ComponentGroup(panel, component.Id, "out/" + group.Key,
                group.Key is { Length: > 0 } name ? name : UiLanguage.Resource("ComponentOutputs"), fields =>
                {
                    foreach (var output in group)
                    {
                        fields.Children.Add(new InspectorRow(output.DisplayName, LiveValue(component.Id, output.Id, false)));
                    }
                });
        }
        InspectComponentTrace(panel, component, schema);
    }

    private void InspectComponentTrace(Panel panel, ScriptComponent component, ComponentSchema schema)
    {
        var model = new ComponentTraceViewModel(component.Id, schema, issue =>
            _ = RunAsync(() => OpenCodeAsync(issue.ScriptId ?? component.ScriptId, issue.Line, issue.Column)));
        var view = new ComponentTraceView { DataContext = model };
        var key = (component.Id, "trace");
        var sections = Sections;
        var section = new InspectorSection(UiLanguage.Resource("ComponentDebug"), view,
            expanded: sections.GetValueOrDefault(key)) { Name = "ComponentDebug" };
        void Read()
        {
            if (!section.IsExpanded)
            {
                return;
            }
            var build = KeepRunningVersion ? workingVersion : currentVersion;
            var error = currentVersion?.Errors.FirstOrDefault(issue => issue.ScriptId == component.ScriptId && issue.IsError);
            model.Show(SequenceEditor.CurrentComponentFrame(component.Id), build?.Build, KeepRunningVersion, error);
        }
        section.ExpansionChanged += expanded =>
        {
            sections[key] = expanded;
            Read();
        };
        FollowPlayhead(section, Read);
        section.AttachedToVisualTree += (_, _) => SequenceEditor.ResultsChanged += Read;
        section.DetachedFromVisualTree += (_, _) => SequenceEditor.ResultsChanged -= Read;
        panel.Children.Add(section);
    }

    private TextBlock LiveValue(Guid component, string port, bool input)
    {
        var result = InspectorRow.Description("");
        result.Classes.Add("dim");
        void Read() => result.Text = SequenceEditor.ComponentValue(component, port, input)?.ToString() ?? "—";
        Read();
        FollowPlayhead(result, Read);
        result.AttachedToVisualTree += (_, _) => SequenceEditor.ResultsChanged += Read;
        result.DetachedFromVisualTree += (_, _) => SequenceEditor.ResultsChanged -= Read;
        AutomationProperties.SetAutomationId(result, (input ? "ComponentSignal-" : "ComponentOutput-") + port);
        return result;
    }

    private void ComponentInput(Panel panel, Clip? clip, ScriptComponent component, ScriptPort port,
        Action<Func<ScriptComponent, ScriptComponent>> change)
    {
        if (port.Type == "Object")
        {
            ComponentObject(panel, component, port);
            return;
        }
        if (port.Type == "Series")
        {
            var values = component.Series.GetValueOrDefault(port.Id, []);
            var text = string.Join(" ", values.Select(value => value.ToString("R", CultureInfo.InvariantCulture)));
            var input = new TextBox { Text = text, PlaceholderText = UiLanguage.Get("ComponentSeries") };
            SequenceText(port.Name, text, value =>
            {
                var numbers = value.Split([' ', ',', '\n', '\t', ';'], StringSplitOptions.RemoveEmptyEntries)
                    .Select(n => float.TryParse(n, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) &&
                        float.IsFinite(number) ? number : throw new InvalidDataException(UiLanguage.Get("SequenceInvalidNumber")))
                    .ToArray();
                change(c => c with { Series = new(c.Series) { [port.Id] = numbers } });
            }, input: input, panel: panel);
            return;
        }
        if (port.ComponentDefault is not { } fallback)
        {
            return;
        }
        if (port.Type == "Number" && component.Music.GetValueOrDefault(port.Id) is { Enabled: true })
        {
            var bound = WorkbenchTemplates.DrivenField(LiveValue(component.Id, port.Id, true));
            AutomationProperties.SetAutomationId(bound, $"ComponentInput-{port.Id}");
            panel.Children.Add(new InspectorRow(port.DisplayName, bound));
            ComponentMusic(panel, bound, component, port, change);
            return;
        }
        var initial = component.Parameters.GetValueOrDefault(port.Id, fallback);
        if (initial.Count != fallback.Count)
        {
            initial = fallback;
        }
        var curve = component.Curves.FirstOrDefault(c => c.Property == port.Id && c.Keys.Length > 0);
        if (curve is not null && curve.Channels != initial.Count)
        {
            curve = null;
        }
        double Time() => Math.Clamp(SequenceEditor.Now - (clip?.Start ?? 0), 0, clip?.Duration ?? SequenceEditor.End);
        PropertyValue Sample() => curve?.EvaluateValue(Time()) ?? initial;
        void Set(PropertyValue value, bool key)
        {
            for (var i = 0; i < value.Count; i++)
            {
                if (value[i] < port.Minimum || value[i] > port.Maximum)
                {
                    throw new InvalidOperationException(UiLanguage.Format("ComponentInvalid", port.Name));
                }
            }
            change(current => ComponentEdits.SetParameter(current, port.Id, value,
                key || curve is not null ? Time() : null));
        }
        Grid grid;
        if (port.Type == "Vector3")
        {
            grid = SequenceChannels(port.DisplayName, Sample(), v => Set(v, false), port.Id,
                v => Set(v, true), panel, Sample);
        }
        else if (port.Type == "Vector2")
        {
            grid = SequenceVector(port.DisplayName, Sample().Vector, v => Set(v, false), port.Id,
                v => Set(v, true), panel, () => Sample().Vector);
        }
        else if (port.Type == "Color")
        {
            byte Channel(int i) => (byte)Math.Clamp(Math.Round(initial[i] * 255), 0, 255);
            var input = InspectorRow.ColorValue($"#{Channel(3):X2}{Channel(0):X2}{Channel(1):X2}{Channel(2):X2}");
            grid = SequenceText(port.Name, input.Text!, text =>
            {
                var color = Color.Parse(text);
                Set(new(color.R / 255d, color.G / 255d, color.B / 255d, color.A / 255d), false);
            }, input: input, panel: panel);
        }
        else
        {
            grid = SequenceNumber(port.DisplayName, Sample().Scalar, v => Set(v, false), v => Set(v, true), panel,
                () => Sample().Scalar);
            ComponentMusic(panel, grid, component, port, change);
        }
        AutomationProperties.SetAutomationId(grid, $"ComponentInput-{port.Id}");
        if (curve is not null)
        {
            var remove = WorkbenchIcon.Button("Minus", "ComponentKeyDelete", () =>
                change(c => c with { Curves = TimelineProperties.SetKey(c.Curves, port.Id, Time(), null) }));
            void Refresh() => remove.IsEnabled = curve.KeyAt(Time()) is not null;
            Refresh();
            FollowPlayhead(remove, Refresh);
            InspectorRow.InsertAction(grid, remove);
            ToolTip.SetTip(grid, UiLanguage.Format("ComponentAnimated", curve.Keys.Length));
        }
    }

    private void ComponentMusic(Panel panel, Grid grid, ScriptComponent component, ScriptPort port,
        Action<Func<ScriptComponent, ScriptComponent>> change)
    {
        var selected = component.Music.GetValueOrDefault(port.Id);
        var sources = MusicSources().ToArray();
        var menu = new MenuFlyout();
        void Set(DriverSource? source) => change(c =>
        {
            var music = new Dictionary<string, PropertyDriver>(c.Music);
            if (source is null)
            {
                music.Remove(port.Id);
            }
            else
            {
                var previous = music.GetValueOrDefault(port.Id) ?? new PropertyDriver(Guid.NewGuid(), DriverOperation.Replace);
                music[port.Id] = previous with
                {
                    Enabled = true, ControllerId = source.ControllerId, Output = source.Output
                };
            }
            return c with { Music = music };
        });
        menu.Items.Add(WorkbenchMenu.Item("Edit", UiLanguage.Get("ComponentManual"), () => Set(null), selected is not null));
        foreach (var source in sources)
        {
            menu.Items.Add(WorkbenchMenu.Item(selected is not null && source.Matches(selected) ? "Check" : "Link",
                source.Label, () => Set(source)));
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(WorkbenchMenu.Item("Plus", UiLanguage.Get("MusicSources"),
            () => _ = RunAsync(() => ManageMusicAsync(selected?.ControllerId))));
        var link = new Button
        {
            Classes = { "tool" }, Name = "ComponentMusic", Flyout = menu, Content = WorkbenchMenu.Icon("Link")
        };
        ToolTip.SetTip(link, UiLanguage.Get("ComponentMusic"));
        AutomationProperties.SetName(link, UiLanguage.Get("ComponentMusic"));
        InspectorRow.InsertAction(grid, link);
        if (selected is not null)
        {
            link.Classes.Add("primary");
            var label = sources.FirstOrDefault(source => source.Matches(selected))?.Label ?? UiLanguage.Get("MusicMissing");
            var hint = InspectorRow.Description(UiLanguage.Resource("ComponentBound", label));
            AutomationProperties.SetAutomationId(hint, "ComponentSource-" + port.Id);
            hint.TextWrapping = TextWrapping.Wrap;
            hint.TextTrimming = TextTrimming.None;
            panel.Children.Add(new InspectorRow("", hint));
        }
    }

    private void ComponentObject(Panel panel, ScriptComponent component, ScriptPort port)
    {
        var target = ComponentObjectField(component, port, !panel.IsEffectivelyEnabled);
        var choices = new List<(Guid? Id, string Name)> { (null, UiLanguage.Get("ComponentObjectNone")) };
        foreach (var track in Document.Sequence.Tracks)
        {
            if (port.ObjectKind is ComponentObjectKind.Any or ComponentObjectKind.Track ||
                port.ObjectKind == ComponentObjectKind.TextTrack && ComponentObjects.IsTextTrack(track))
            {
                choices.Add((track.Id, track.Name));
            }
            if (port.ObjectKind is ComponentObjectKind.Any or ComponentObjectKind.Clip)
            {
                choices.AddRange(track.Clips.Select(c => ((Guid?)c.Id, $"{track.Name} / {c.Name}")));
            }
            else if (port.ObjectKind == ComponentObjectKind.TextClip)
            {
                choices.AddRange(track.Clips.Where(ComponentObjects.IsTextClip).Select(c => ((Guid?)c.Id, $"{track.Name} / {c.Name}")));
            }
        }
        choices.AddRange(Document.Assets.Where(a => ComponentObjects.Accepts(port.ObjectKind, a)).Select(a => ((Guid?)a.Id, a.Name)));
        choices.AddRange(Document.Resources.Where(r => ComponentObjects.Accepts(port.ObjectKind, r)).Select(r => ((Guid?)r.Id, r.Name)));
        var picker = ReferencePicker(target, [.. choices], target.AssetId, "ComponentObject", thumbnail: port.Thumbnail);
        if (picker.Picker.SelectedIndex < 0 && target.AssetId is { } id)
        {
            // A narrowed declaration can leave an old binding that must not become a selectable option.
            picker.Picker.PlaceholderText = ComponentObjects.Accepts(ComponentObjectKind.Any, Document, id)
                ? UiLanguage.Format("ScriptObjectTypeMismatch", port.Name) : UiLanguage.Get("MusicMissing");
        }
        AutomationProperties.SetAutomationId(picker, $"ComponentInput-{port.Id}");
        panel.Children.Add(new InspectorRow(port.Name, picker));
    }
}
