using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private string VariablePreview(TimelineVariable variable)
    {
        var value = variable.DefaultValue;
        return variable.Kind switch
        {
            BlackboardKind.Asset => Document.Assets.FirstOrDefault(asset => asset.Id == value.AssetId)?.Name ??
                UiLanguage.Get("InspectorNoAsset"),
            BlackboardKind.Font => DefaultFonts.Choices(Document).FirstOrDefault(font => font.Id == value.AssetId)?.Name ??
                UiLanguage.Get("InspectorNoAsset"),
            BlackboardKind.Boolean => value.Value?.X == 1 ? "✓" : "—",
            BlackboardKind.Color => $"#{(uint)(value.Value?.X ?? 0):X8}",
            BlackboardKind.Enum => variable.Choices.ElementAtOrDefault((int)(value.Value?.X ?? -1)) ?? "—",
            BlackboardKind.String => value.Text?.ReplaceLineEndings(" ") ?? "",
            _ => value.Value?.ToString() ?? "—"
        };
    }

    private Grid EditVariableValue(Panel panel, UiLabel title, TimelineVariable variable, BlackboardValue initial,
        Action<BlackboardValue> set)
    {
        void Number(PropertyValue value) => set(new() { Value = value });
        Grid Add(Control editor)
        {
            var grid = new Grid { ColumnDefinitions = new("*"), Children = { editor } };
            panel.Children.Add(new InspectorRow(title, grid));
            return grid;
        }
        switch (variable.Kind)
        {
            case BlackboardKind.String:
                var input = new TextBox { Text = initial.Text, MinWidth = 36 };
                return SequenceText(title, input.Text ?? "", _ => set(new() { Text = input.Text ?? "" }),
                    input: input, panel: panel);
            case BlackboardKind.Color:
                var code = $"#{(uint)initial.Value!.Value.X:X8}";
                return SequenceText(title, code, text => Number(Color.Parse(text).ToUInt32()),
                    input: InspectorRow.ColorValue(code), panel: panel);
            case BlackboardKind.Boolean:
                var toggle = new CheckBox { IsChecked = initial.Value?.X == 1 };
                toggle.Click += (_, _) => Number(toggle.IsChecked == true ? 1 : 0);
                return Add(toggle);
            case BlackboardKind.Enum:
                var choices = new ComboBox
                {
                    ItemsSource = variable.Choices, SelectedIndex = (int)initial.Value!.Value.X,
                    HorizontalAlignment = HorizontalAlignment.Stretch
                };
                choices.SelectionChanged += (_, _) =>
                {
                    if (choices.SelectedIndex >= 0 && choices.SelectedIndex != initial.Value.Value.X)
                    {
                        Number(choices.SelectedIndex);
                    }
                };
                return Add(choices);
            case BlackboardKind.Font:
            case BlackboardKind.Asset:
                var font = variable.Kind == BlackboardKind.Font;
                (Guid? Id, string Name)[] options = font
                    ? DefaultFonts.Choices(Document).Select(item => ((Guid?)item.Id, item.Name)).ToArray()
                    : [(null, UiLanguage.Get("InspectorNoAsset")), .. Document.Assets
                        .Where(a => a.Kind == variable.AssetKind).Select(a => ((Guid?)a.Id, a.Name))];
                var target = new AssetReferenceField(variable.Id, TimelineBlackboard.Key(variable.Id),
                    [font ? "Font" : variable.AssetKind!.Value.ToString()], initial.AssetId, !font);
                return Add(ReferencePicker(target, options, initial.AssetId, "TimelineVariableAsset",
                    id => set(new() { AssetId = id })));
            default:
                var initialNumber = initial.Value!.Value;
                return initialNumber.Count == 1
                    ? SequenceNumber(title, initialNumber.X, v => Number(v), panel: panel)
                    : SequenceChannels(title, initialNumber, Number, TimelineBlackboard.Key(variable.Id), panel: panel);
        }
    }

    private void InspectTimelineInputs(Track track, Clip clip)
    {
        var inputs = TimelineBlackboardEditor.InputFields(Document, clip);
        if (inputs.Length == 0)
        {
            return;
        }
        ComponentGroup(properties, clip.Id, "TimelineInputs", UiLanguage.Resource("CompositionParameters"), panel =>
        {
            var snapshot = Document;
            foreach (var input in inputs)
            {
                var variable = input.Variable!;
                var key = input.Address.Target.Property;
                var channel = new TimelineRow(track, 0, 0, false, clip, Property: key, Label: variable.Name)
                {
                    Input = input
                };
                void Write(BlackboardValue? value)
                {
                    if (CanEditVariable(snapshot, panel))
                    {
                        SequenceEditor.Commit(_ => TimelineBlackboardEditor.SetInput(Document, clip.Id, variable.Id, value));
                    }
                }
                Grid grid;
                if (input.Animatable)
                {
                    grid = InspectChannel(channel, variable.Name, panel);
                }
                else
                {
                    var value = clip.BlackboardInputs.GetValueOrDefault(variable.Id, variable.DefaultValue);
                    grid = EditVariableValue(panel, variable.Name, variable, value, Write);
                    if (!VariableBinding(grid, clip.Id, key, input) && input.Drivable)
                    {
                        AttachDrivers(channel, variable.Name, grid, panel, value.Value);
                    }
                }
                AutomationProperties.SetAutomationId(grid, $"TimelineInput-{variable.Id:N}");
                if (clip.BlackboardInputs.ContainsKey(variable.Id) && snapshot.Sequence.Blackboard.Bound(input.Address.Target) is null)
                {
                    AddRestore(grid, "CompositionResetValue", () => Write(null));
                }
            }
        });
    }
}
