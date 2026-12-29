using System.Globalization;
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
    private void InspectComponentFields(Panel panel, Clip? clip, ScriptComponent component, ComponentSchema schema,
        Action<Func<ScriptComponent, ScriptComponent>> change)
    {
        var known = schema.Inputs.Select(port => port.Id).ToHashSet();
        if (component.Parameters.Keys.Concat(component.Music.Keys).Concat(component.Series.Keys).Concat(component.Objects.Keys)
            .Concat(component.Curves.Select(c => c.Property)).Any(id => !known.Contains(id)))
        {
            panel.Children.Add(InspectorRow.Description(UiLanguage.Resource("ComponentSchemaChanged")));
        }
        foreach (var group in schema.Inputs.GroupBy(port => port.Group))
        {
            if (!string.IsNullOrWhiteSpace(group.Key))
            {
                panel.Children.Add(Label(group.Key, 12));
            }
            foreach (var port in group)
            {
                ComponentInput(panel, clip, component, port, change);
            }
        }
        if (schema.Outputs.Any())
        {
            var header = Label(UiLanguage.Resource("ComponentOutputs"), 11);
            ToolTip.SetTip(header, UiLanguage.Get("ComponentSource"));
            panel.Children.Add(header);
        }
        foreach (var output in schema.Outputs)
        {
            panel.Children.Add(new InspectorRow(output.Name, LiveValue(component.Id, output.Id, false)));
        }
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
            ComponentObject(panel, component, port, change);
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
            var bound = new Grid { ColumnDefinitions = new("*"), Children = { LiveValue(component.Id, port.Id, true) } };
            AutomationProperties.SetAutomationId(bound, $"ComponentInput-{port.Id}");
            panel.Children.Add(new InspectorRow(port.Name, bound));
            ComponentMusic(panel, bound, component, port, change);
            return;
        }
        var initial = component.Parameters.GetValueOrDefault(port.Id, fallback);
        if (initial.Count != fallback.Count)
        {
            panel.Children.Add(InspectorRow.Description(UiLanguage.Resource("ComponentSchemaChanged")));
            initial = fallback;
        }
        var curve = component.Curves.FirstOrDefault(c => c.Property == port.Id && c.Keys.Length > 0);
        if (curve is not null && (initial.Count > 2 || curve.IsVector != (initial.Count == 2)))
        {
            panel.Children.Add(InspectorRow.Description(UiLanguage.Resource("ComponentSchemaChanged")));
            curve = null;
        }
        double Time() => Math.Clamp(SequenceEditor.Now - (clip?.Start ?? 0), 0, clip?.Duration ?? SequenceEditor.End);
        PropertyValue Sample() => curve is null ? initial :
            curve.IsVector ? new(curve.EvaluateVector(Time())) : new(curve.Evaluate(Time()));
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
        if (port.Type == "Vector2")
        {
            grid = SequenceVector(port.Name, Sample().Vector, v => Set(v, false), port.Id,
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
            grid = SequenceNumber(port.Name, Sample().Scalar, v => Set(v, false), v => Set(v, true), panel,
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
            Grid.SetColumn(remove, grid.ColumnDefinitions.Count);
            grid.ColumnDefinitions.Add(new(GridLength.Auto));
            grid.Children.Add(remove);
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
        Grid.SetColumn(link, grid.ColumnDefinitions.Count);
        grid.ColumnDefinitions.Add(new(GridLength.Auto));
        grid.Children.Add(link);
        if (selected is not null)
        {
            link.Classes.Add("primary");
            var label = sources.FirstOrDefault(source => source.Matches(selected))?.Label ?? UiLanguage.Get("SequenceMissing");
            panel.Children.Add(InspectorRow.Description(UiLanguage.Resource("ComponentBound", label)));
        }
    }

    private void ComponentObject(Panel panel, ScriptComponent component, ScriptPort port,
        Action<Func<ScriptComponent, ScriptComponent>> change)
    {
        var choices = new List<(Guid Id, string Name)> { (Guid.Empty, UiLanguage.Get("ComponentObjectNone")) };
        foreach (var track in Document.Sequence.Tracks)
        {
            choices.Add((track.Id, track.Name));
            choices.AddRange(track.Clips.Select(c => (c.Id, $"{track.Name} / {c.Name}")));
        }
        choices.AddRange(Document.Assets.Select(a => (a.Id, a.Name)));
        choices.AddRange(Document.Resources.Select(r => (r.Id, r.Name)));
        var id = component.Objects.GetValueOrDefault(port.Id);
        if (!choices.Any(choice => choice.Id == id))
        {
            choices.Add((id, UiLanguage.Get("SequenceMissing")));
        }
        var picker = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = choices.Select(c => c.Name).ToArray(),
            SelectedIndex = choices.FindIndex(c => c.Id == id)
        };
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedIndex < 0)
            {
                return;
            }
            var selected = choices[picker.SelectedIndex].Id;
            change(c =>
            {
                var objects = new Dictionary<string, Guid>(c.Objects);
                if (selected == Guid.Empty)
                {
                    objects.Remove(port.Id);
                }
                else
                {
                    objects[port.Id] = selected;
                }
                return c with { Objects = objects };
            });
        };
        panel.Children.Add(new InspectorRow(port.Name, picker));
    }
}
