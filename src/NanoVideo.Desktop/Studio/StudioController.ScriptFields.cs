using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private void RenderScriptField(Panel panel, Clip? clip, ScriptComponent component, ScriptPort field,
        Action<Func<ScriptComponent, ScriptComponent>> change, InspectorFieldLayout? layout)
    {
        if (field.Children is not null)
        {
            if (field.Type == "Composite" && field.Member.Length == 0)
            {
                Populate(panel);
            }
            else
            {
                ComponentGroup(panel, component.Id, "tree/" + field.Id, field.Name, Populate);
            }
            return;
        }

        void Populate(Panel body)
        {
            var children = ComponentValues.Children(field, component.Fields).OrderBy(item => item.Order).ToArray();
            if (field.Type == "List")
            {
                var ids = ComponentValues.Items(component.Fields, field.Id);
                for (var index = 0; index < children.Length; index++)
                {
                    var item = children[index];
                    var target = index;
                    var id = ids[index];
                    var up = WorkbenchIcon.Button("Max", "InspectorMoveUp", () =>
                        change(c => ComponentValues.Move(c, field, id, target - 1)));
                    var down = WorkbenchIcon.Button("Min", "InspectorMoveDown", () =>
                        change(c => ComponentValues.Move(c, field, id, target + 1)));
                    var remove = WorkbenchIcon.Button("Close", "ComponentRemove", () =>
                        change(c => ComponentValues.Remove(c, field, id)));
                    up.IsEnabled = index > 0;
                    down.IsEnabled = index + 1 < children.Length;
                    AutomationProperties.SetAutomationId(up, $"InspectorUp-{item.Id}");
                    AutomationProperties.SetAutomationId(down, $"InspectorDown-{item.Id}");
                    AutomationProperties.SetAutomationId(remove, $"InspectorRemove-{item.Id}");
                    body.Children.Add(Row(Label($"#{index + 1}"), up, down, remove));
                    LayoutFields(body, component, [item], (targetPanel, child, controls) =>
                        RenderScriptField(targetPanel, clip, component, child, change, controls), layout);
                }
                var add = Button(UiLanguage.Resource("InspectorInsert"), () =>
                    change(c => ComponentValues.Insert(c, field, Guid.NewGuid())));
                AutomationProperties.SetAutomationId(add, $"InspectorAdd-{field.Id}");
                body.Children.Add(add);
            }
            else
            {
                LayoutFields(body, component, children, (target, child, controls) =>
                    RenderScriptField(target, clip, component, child, change, controls), layout);
            }
        }
        var input = Column();
        input.Spacing = 4;
        Control controls = input;
        if (field.LiteralDefault is not null)
        {
            LiteralInput(input, component, field, change);
        }
        else
        {
            ComponentInput(input, clip, component, field, change);
        }
        var overridden = component.Parameters.ContainsKey(field.Id) || component.Objects.ContainsKey(field.Id) ||
            component.Series.ContainsKey(field.Id) || component.Fields?.Values.ContainsKey(field.Id) == true;
        if (overridden)
        {
            var reset = WorkbenchIcon.Button("Restore", "Reset", () => change(c => ComponentValues.Reset(c, field)));
            reset.VerticalAlignment = VerticalAlignment.Top;
            AutomationProperties.SetAutomationId(reset, $"InspectorReset-{field.Id}");
            if (input.Children.FirstOrDefault() is InspectorRow row)
            {
                row.AddAction(reset);
            }
            else
            {
                Grid.SetColumn(reset, 1);
                controls = new Grid { ColumnDefinitions = new("*,Auto"), Children = { input, reset } };
            }
        }
        panel.Children.Add(controls);
        if (field.Presets is { } presets)
        {
            var row = new WrapPanel { ItemSpacing = 4, LineSpacing = 4 };
            foreach (var preset in presets)
            {
                var button = Button(preset.Label, () => change(c => ComponentValues.Set(c, field, preset.Value)));
                AutomationProperties.SetAutomationId(button, $"InspectorPreset-{field.Id}-{preset.Label}");
                row.Children.Add(button);
            }
            panel.Children.Add(row);
        }
    }

    private static void LiteralInput(Panel panel, ScriptComponent component, ScriptPort field,
        Action<Func<ScriptComponent, ScriptComponent>> change)
    {
        var initial = ComponentValues.Read(component.Fields, field).Value;
        void Set(string value)
        {
            if (value != initial)
            {
                change(c => ComponentValues.Set(c, field, new(field.Type, value)));
            }
        }
        Control editor;
        if (field.Type == "Boolean")
        {
            var toggle = new CheckBox { IsChecked = initial == "true" };
            toggle.Click += (_, _) => Set(toggle.IsChecked == true ? "true" : "false");
            editor = toggle;
        }
        else if (field.Type == "Enum")
        {
            var choices = new ComboBox { ItemsSource = field.Choices, SelectedItem = initial };
            choices.SelectionChanged += (_, _) =>
            {
                if (choices.SelectedItem is string choice)
                {
                    Set(choice);
                }
            };
            editor = choices;
        }
        else
        {
            var text = new TextBox { Text = initial, MinWidth = 36 };
            void Apply() => Set(text.Text ?? "");
            var apply = WorkbenchIcon.Button("Check", "Apply", Apply);
            apply.IsVisible = false;
            text.TextChanged += (_, _) => apply.IsVisible = text.Text != initial;
            text.KeyDown += (_, args) =>
            {
                if (args.Key == Key.Enter)
                {
                    Apply();
                    args.Handled = true;
                }
                else if (args.Key == Key.Escape)
                {
                    text.Text = initial;
                    args.Handled = true;
                }
            };
            Grid.SetColumn(apply, 1);
            editor = new Grid { ColumnDefinitions = new("*,Auto"), Children = { text, apply } };
        }
        AutomationProperties.SetAutomationId(editor, "ComponentInput-" + field.Id);
        if (field.HorizontalGroup is not null)
        {
            var title = InspectorRow.Description(field.DisplayName);
            title.Classes.Add("dim");
            AutomationProperties.SetName(editor, field.DisplayName);
            editor.HorizontalAlignment = HorizontalAlignment.Stretch;
            panel.Children.Add(new StackPanel { Spacing = 3, Children = { title, editor } });
        }
        else
        {
            panel.Children.Add(new InspectorRow(field.DisplayName, editor));
        }
    }
}
