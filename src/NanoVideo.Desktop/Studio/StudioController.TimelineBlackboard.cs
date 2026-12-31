using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private static string VariableType(BlackboardKind kind, AssetKind? asset) =>
        kind == BlackboardKind.Asset && asset.HasValue ? ReferenceType(asset.Value.ToString()) :
            UiLanguage.Get("BoardType" + kind);

    private static TimelineVariable NewVariable(BlackboardKind kind, AssetKind? asset, string name)
    {
        var value = kind switch
        {
            BlackboardKind.Asset => new BlackboardValue(),
            BlackboardKind.Font => new() { AssetId = DefaultFonts.SansId },
            BlackboardKind.String => new() { Text = "" },
            BlackboardKind.Color => new() { Value = 0xFFFFFFFF },
            BlackboardKind.Vector2 => new() { Value = new(0, 0) },
            BlackboardKind.Vector3 => new() { Value = new(0, 0, 0) },
            BlackboardKind.Vector4 => new() { Value = new(0, 0, 0, 0) },
            _ => new() { Value = 0 }
        };
        return new(Guid.NewGuid(), name, kind, value)
        {
            AssetKind = asset, Choices = kind == BlackboardKind.Enum ? ["A", "B"] : []
        };
    }

    private string NewVariableName(string basis)
    {
        var names = Document.Sequence.Blackboard.Variables.Select(v => v.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var name = basis;
        for (var i = 2; names.Contains(name); i++)
        {
            name = $"{basis} {i}";
        }
        return name;
    }

    private static void VariableTypes(ItemCollection items, Action<BlackboardKind, AssetKind?> choose)
    {
        foreach (var kind in Enum.GetValues<BlackboardKind>())
        {
            if (kind is BlackboardKind.Color or BlackboardKind.Asset)
            {
                items.Add(new Separator());
            }
            if (kind == BlackboardKind.Asset)
            {
                var media = WorkbenchMenu.Item("Video", VariableType(kind, null));
                foreach (var asset in Enum.GetValues<AssetKind>())
                {
                    media.Items.Add(WorkbenchMenu.Item(asset.ToString(), VariableType(kind, asset),
                        () => choose(kind, asset), asset: true));
                }
                items.Add(media);
                continue;
            }
            var item = WorkbenchMenu.Item(kind switch
            {
                BlackboardKind.Font => "Font",
                BlackboardKind.String => "TextLayer",
                BlackboardKind.Boolean => "Check",
                BlackboardKind.Color => "ShapeLayer",
                _ => "Variable"
            }, VariableType(kind, null), () => choose(kind, null));
            item.Name = "BoardType" + kind;
            items.Add(item);
        }
    }

    private bool CanEditVariable(ProjectDocument source, Control owner) =>
        !closing && !Operations.IsEditingRestricted && owner.IsAttachedToVisualTree() && owner.IsEffectivelyEnabled &&
        source.TimelineId == Document.TimelineId && source.Sequence == Document.Sequence;

    private static void FocusVariable(Control section, Guid id)
    {
        Dispatcher.UIThread.Post(() =>
        {
            var name = section.GetVisualDescendants().OfType<TextBox>()
                .FirstOrDefault(box => box.Name == "TimelineVariableName" && box.Tag is Guid key && key == id);
            if (name is not null)
            {
                name.BringIntoView();
                name.Focus();
                name.SelectAll();
            }
        }, DispatcherPriority.Loaded);
    }

    private void InspectTimelineBlackboard(Panel panel)
    {
        var snapshot = Document;
        var key = (snapshot.TimelineId, "TimelineBlackboard");
        var sections = Sections;
        var add = new Button { Name = "AddTimelineVariable", Classes = { "tool" }, Content = WorkbenchMenu.Icon("Plus") };
        UiLanguage.Bind(add, ToolTip.TipProperty, "BoardAdd");
        UiLanguage.Bind(add, AutomationProperties.NameProperty, "BoardAdd");
        var body = Column();
        var section = new InspectorSection(UiLanguage.Resource("Blackboard"), body,
            expanded: sections.GetValueOrDefault(key, true), action: add) { Name = "TimelineBlackboard" };
        section.ExpansionChanged += value => sections[key] = value;
        panel.Children.Add(section);
        void Create(TimelineVariable variable)
        {
            if (!CanEditVariable(snapshot, section))
            {
                return;
            }
            sections[key] = true;
            SequenceEditor.Commit(_ => TimelineBlackboardEditor.Add(Document, variable));
            FocusVariable(panel, variable.Id);
        }
        var create = new MenuFlyout();
        VariableTypes(create.Items, (kind, asset) => Create(NewVariable(kind, asset, NewVariableName(VariableType(kind, asset)))));
        add.Flyout = create;
        var variables = snapshot.Sequence.Blackboard.Variables;
        for (var index = 0; index < variables.Length; index++)
        {
            var position = index;
            var variable = variables[index];
            var block = Column();
            block.Spacing = 3;
            var handle = WorkbenchIcon.Button("MoveRange", "BoardDrag", () => FocusVariable(block, variable.Id));
            handle.Name = "TimelineVariableHandle";
            handle.Tag = variable.Id;
            handle.Padding = new(1);
            handle.MinWidth = 20;
            TimelineVariableDrag.Source(handle, variable);
            var name = new TextBox
            {
                Name = "TimelineVariableName", Text = variable.Name, Tag = variable.Id,
                MinWidth = 30, FontSize = 12, Padding = new(5, 3)
            };
            UiLanguage.Bind(name, AutomationProperties.NameProperty, "GraphVariableName");
            void Update(TimelineVariable next, int? to = null)
            {
                if (CanEditVariable(snapshot, block) && (variable != next || to is not null && to != position))
                {
                    SequenceEditor.Commit(_ => TimelineBlackboardEditor.Update(Document, next, to));
                }
            }
            void Rename()
            {
                var label = name.Text?.Trim() ?? "";
                if (label != variable.Name)
                {
                    Update(variable with { Name = label });
                }
                if (snapshot.Sequence == Document.Sequence)
                {
                    name.Text = variable.Name;
                }
            }
            name.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    Rename();
                }
                else if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    name.Text = variable.Name;
                }
            };
            name.LostFocus += (_, _) => Rename();
            var type = InspectorRow.Description(VariableType(variable.Kind, variable.AssetKind));
            type.MaxWidth = 88;
            type.Classes.Add("dim");
            var publish = WorkbenchIcon.Button(variable.IsPublic ? "Eye" : "EyeOff",
                variable.IsPublic ? "BoardPublic" : "BoardInternal",
                () => Update(variable with { IsPublic = !variable.IsPublic }));
            publish.Name = "TimelineVariablePublic";
            publish.Tag = variable.Id;
            var menu = new InspectorMenu("TimelineVariableMenu");
            menu.Add("Edit", "Rename", () => FocusVariable(block, variable.Id));
            menu.Add("Copy", "BoardDuplicate", () => Create(variable with
            {
                Id = Guid.NewGuid(), Name = NewVariableName(variable.Name)
            }));
            var typeMenu = menu.Add("Variable", "BoardChangeType", null);
            VariableTypes(typeMenu.Items, (kind, asset) =>
            {
                if (variable.Kind != kind || variable.AssetKind != asset)
                {
                    Update(NewVariable(kind, asset, variable.Name) with { Id = variable.Id, IsPublic = variable.IsPublic });
                }
            });
            var uses = menu.Add("Search", "BoardUses", null);
            ((MenuFlyout)menu.Trigger.Flyout!).Opening += (_, _) =>
            {
                uses.Items.Clear();
                uses.IsEnabled = PopulateVariableUses(uses, variable, snapshot);
            };
            menu.Add("Max", "InspectorMoveUp", () => Update(variable, position - 1)).IsEnabled = position > 0;
            menu.Add("Min", "InspectorMoveDown", () => Update(variable, position + 1)).IsEnabled = position < variables.Length - 1;
            menu.Add("Trash", "Remove", () =>
            {
                if (CanEditVariable(snapshot, block))
                {
                    SequenceEditor.Commit(_ => TimelineBlackboardEditor.Remove(Document, variable.Id));
                }
            });
            var header = new Grid
            {
                ColumnDefinitions = new("Auto,*,Auto,Auto,Auto"), ColumnSpacing = 3,
                Children = { handle, name, type, publish, menu.Trigger }
            };
            for (var column = 1; column < header.Children.Count; column++)
            {
                Grid.SetColumn(header.Children[column], column);
            }
            block.Children.Add(header);
            TimelineVariableDrag.Target(block, DragDropEffects.Move, v => v.Id != variable.Id &&
                CanEditVariable(snapshot, block) && variables.Any(item => ReferenceEquals(v, item)), (v, after) =>
            {
                var from = Array.IndexOf(variables, v);
                var to = position + (after ? 1 : 0) - (from < position ? 1 : 0);
                if (to != from)
                {
                    SequenceEditor.Commit(_ => TimelineBlackboardEditor.Update(Document, v, to));
                }
            });
            if (variable.Kind == BlackboardKind.Enum)
            {
                SequenceText(UiLanguage.Resource("BoardChoices"), string.Join(", ", variable.Choices), value =>
                {
                    var choices = value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                    if (choices.Length > 0 && choices.Distinct().Count() == choices.Length)
                    {
                        Update(variable with
                        {
                            Choices = choices, DefaultValue = new()
                            {
                                Value = Math.Min(choices.Length - 1, variable.DefaultValue.Value!.Value.X)
                            }
                        });
                    }
                    else
                    {
                        transport.Status = UiLanguage.Get("BoardInvalidChoices");
                    }
                }, panel: block);
            }
            var field = EditVariableValue(block, UiLanguage.Resource("NodeDefault"), variable, variable.DefaultValue,
                next => Update(variable with { DefaultValue = next }));
            AutomationProperties.SetAutomationId(field, $"TimelineDefault-{variable.Id:N}");
            body.Children.Add(block);
        }
    }
}
