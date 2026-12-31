using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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
    private void VariableGroup(InspectorRow row, Panel panel, Guid owner, params (string Property, string Title)[] fields)
    {
        var popup = new MenuFlyout();
        var action = new Button { Name = "VariableGroup", Classes = { "tool" }, Content = WorkbenchMenu.Icon("Variable"), Flyout = popup };
        UiLanguage.Bind(action, ToolTip.TipProperty, "BoardBind");
        UiLanguage.Bind(action, AutomationProperties.NameProperty, "BoardBind");
        row.VariableAction(action, null);
        void Populate(ItemCollection items)
        {
            foreach (var old in items.OfType<MenuItem>().Where(item => item.Name == "VariableMember").ToArray())
            {
                items.Remove(old);
            }
            foreach (var (property, title) in fields)
            {
                var member = WorkbenchMenu.Item("Variable", UiLanguage.Get(title));
                member.Name = "VariableMember";
                VariableBinding(row, owner, property, groupItems: member.Items);
                items.Add(member);
            }
        }
        popup.Opening += (_, _) => Populate(popup.Items);
        var context = new ContextMenu();
        context.Opening += (_, _) => Populate(context.Items);
        row.ContextMenu = context;
        foreach (var (property, title) in fields)
        {
            if (Document.Sequence.Blackboard.Bound(new(owner, property)) is not null)
            {
                var summary = new InspectorRow(UiLanguage.Resource(title), "");
                panel.Children.Add(summary);
                VariableBinding(summary, owner, property);
            }
        }
    }

    private bool VariableBinding(Control control, Guid owner, string property, CompositionField? field = null,
        ItemCollection? groupItems = null)
    {
        var row = control as InspectorRow ?? control.Parent as InspectorRow ?? control.Parent?.Parent as InspectorRow;
        if (row is null)
        {
            return false;
        }
        var snapshot = Document;
        var board = snapshot.Sequence.Blackboard;
        var address = field?.Address ?? new CompositionAddress(new(owner, property));
        var binding = board.Bindings.FirstOrDefault(b => b.Address == address);
        var current = board.Variables.FirstOrDefault(v => v.Id == binding?.VariableId);

        CompositionField? Field() => field ??= CompositionFields(snapshot, [address]).FirstOrDefault();
        bool Active() => CanEditVariable(snapshot, row);
        bool Compatible(TimelineVariable variable) => variable.Id != current?.Id && Field() is { } candidate &&
            TimelineBlackboardEditor.Compatible(variable, candidate) &&
            (variable.Kind is not (BlackboardKind.Asset or BlackboardKind.Font) || variable.DefaultValue.AssetId.HasValue);

        async Task ApplyAsync(TimelineVariable variable, bool create = false)
        {
            if (!Active() || Field() is not { } target)
            {
                return;
            }
            var animation = binding is null && (target.Keys.Length > 0 || target.Drivers.Any(d => d.Enabled));
            if (create)
            {
                var name = new TextBox { Name = "NewBoundVariableName", Text = variable.Name };
                var actions = Row();
                var body = Column(new InspectorRow(UiLanguage.Resource("GraphVariableName"), name),
                    new InspectorRow(UiLanguage.Resource("SequenceType"), VariableType(variable.Kind, variable.AssetKind)));
                if (animation)
                {
                    body.Children.Add(Label(UiLanguage.Resource("BoardPause")));
                }
                body.Children.Add(actions);
                var dialog = Dialog(UiLanguage.Get("BoardCreateBind"), body, 380);
                var ok = Button(UiLanguage.Resource("BoardCreateBind"), () => dialog.Close(true), true);
                ok.Name = "ConfirmVariableBinding";
                ok.IsDefault = true;
                void ValidateName() => ok.IsEnabled = !string.IsNullOrWhiteSpace(name.Text) &&
                    (variable.Kind is not (BlackboardKind.Asset or BlackboardKind.Font) || variable.DefaultValue.AssetId.HasValue) &&
                    !board.Variables.Any(item => string.Equals(item.Name, name.Text?.Trim(), StringComparison.OrdinalIgnoreCase));
                if (variable.Kind is BlackboardKind.Asset or BlackboardKind.Font && !variable.DefaultValue.AssetId.HasValue)
                {
                    body.Children.Remove(actions);
                    EditVariableValue(body, UiLanguage.Resource("NodeDefault"), variable, variable.DefaultValue, value =>
                    {
                        variable = variable with { DefaultValue = value };
                        ValidateName();
                    });
                    body.Children.Add(actions);
                }
                name.TextChanged += (_, _) => ValidateName();
                ValidateName();
                actions.Children.AddRange([ok, Button(UiLanguage.Resource("Cancel"), () => dialog.Close(false))]);
                dialog.Opened += (_, _) =>
                {
                    name.Focus();
                    name.SelectAll();
                };
                if (!await dialog.ShowDialog<bool>(Window))
                {
                    return;
                }
                variable = variable with { Name = name.Text!.Trim() };
            }
            else if (animation && await Choose(Window, UiLanguage.Get("BoardBind"), UiLanguage.Get("BoardPause"),
                         UiLanguage.Get("BoardBind"), UiLanguage.Get("Cancel")) != 1)
            {
                return;
            }
            if (Active())
            {
                SequenceEditor.Commit(_ =>
                {
                    var next = create ? Document with { Sequence = TimelineBlackboardEditor.Add(Document, variable) } : Document;
                    return TimelineBlackboardEditor.Bind(next, variable.Id, address, target);
                });
            }
        }
        void Apply(TimelineVariable variable) => _ = RunAsync(() => ApplyAsync(variable));
        void Create()
        {
            if (Field() is { } target)
            {
                var label = NewVariableName(CompositionFieldPicker.Label(target));
                var variable = TimelineBlackboardEditor.Create(target, label);
                if (variable.Kind == BlackboardKind.Asset && target.AssetId.HasValue &&
                    snapshot.Assets.FirstOrDefault(asset => asset.Id == target.AssetId) is { } media && target.Accepts(media.Kind))
                {
                    variable = variable with { AssetKind = media.Kind };
                }
                _ = RunAsync(() => ApplyAsync(variable, true));
            }
        }
        void Unbind()
        {
            if (Active())
            {
                SequenceEditor.Commit(_ => TimelineBlackboardEditor.Unbind(Document, address));
            }
        }
        void Locate()
        {
            if (Active() && current is not null)
            {
                componentSections[(Document.TimelineId, "TimelineBlackboard")] = true;
                _ = TimelineSettingsAsync();
                FocusVariable(mainProperties, current.Id);
            }
        }

        void Fill(ItemCollection items)
        {
            items.Add(WorkbenchMenu.Item("Plus", UiLanguage.Get("BoardCreateBind"), Create));
            foreach (var variable in board.Variables.Where(Compatible))
            {
                items.Add(WorkbenchMenu.Item("Variable", variable.Name, () => Apply(variable)));
            }
            if (current is not null)
            {
                items.Add(WorkbenchMenu.Item("Search", UiLanguage.Get("BoardLocate"), Locate));
            }
            if (binding is not null)
            {
                items.Add(WorkbenchMenu.Item("Close", UiLanguage.Get("BoardUnbind"), Unbind));
            }
        }
        if (groupItems is not null)
        {
            Fill(groupItems);
            return binding is not null;
        }
        var action = new Button
        {
            Name = "VariableBinding", Tag = address, Content = WorkbenchMenu.Icon("Variable"),
            Classes = { "tool" }
        };
        UiLanguage.Bind(action, ToolTip.TipProperty, "BoardBind");
        UiLanguage.Bind(action, AutomationProperties.NameProperty, "BoardBind");
        AutomationProperties.SetAutomationId(row, $"Binding-{owner:N}-{property}");
        var popup = new Flyout();
        action.Flyout = popup;
        popup.Opening += (_, _) =>
        {
            var search = new TextBox { Name = "VariableSearch", PlaceholderText = UiLanguage.Get("BoardSearch") };
            var choices = Column();
            choices.Spacing = 2;
            var body = Column(search, new ScrollViewer { MaxHeight = 232, Content = choices });
            body.Width = 246;
            body.Spacing = 3;
            Button Option(string name, string label, Action select)
            {
                var item = Button(label, () =>
                {
                    popup.Hide();
                    select();
                });
                item.Name = name;
                item.Classes.Add("menu-entry");
                item.HorizontalAlignment = HorizontalAlignment.Stretch;
                item.HorizontalContentAlignment = HorizontalAlignment.Left;
                return item;
            }
            var compatible = board.Variables.Where(Compatible).ToArray();
            void Filter()
            {
                choices.Children.Clear();
                foreach (var item in compatible.Where(v => v.Name.Contains(search.Text?.Trim() ?? "", StringComparison.OrdinalIgnoreCase)))
                {
                    var choice = Option("BindTimelineVariable", item.Name, () => Apply(item));
                    choice.Tag = item.Id;
                    ToolTip.SetTip(choice, VariablePreview(item));
                    choices.Children.Add(choice);
                }
            }
            Filter();
            search.TextChanged += (_, _) => Filter();
            body.Children.Add(Option("CreateTimelineVariable", UiLanguage.Get("BoardCreateBind"), Create));
            if (current is not null)
            {
                body.Children.Add(Option("LocateTimelineVariable", UiLanguage.Get("BoardLocate"), Locate));
            }
            if (binding is not null)
            {
                body.Children.Add(Option("UnbindTimelineVariable", UiLanguage.Get("BoardUnbind"), Unbind));
            }
            popup.Content = body;
            Dispatcher.UIThread.Post(() => search.Focus(), DispatcherPriority.Loaded);
        };
        var menu = new ContextMenu();
        menu.Opening += (_, _) =>
        {
            var existing = menu.Items.OfType<MenuItem>().FirstOrDefault(item => item.Name == "CompositionExpose");
            menu.Items.Clear();
            if (existing is not null)
            {
                menu.Items.Add(existing);
                menu.Items.Add(new Separator());
            }
            Fill(menu.Items);
        };
        row.ContextMenu = menu;
        TimelineVariableDrag.Target(row, DragDropEffects.Copy, variable => Active() &&
            board.Variables.Any(item => ReferenceEquals(item, variable)) && Compatible(variable), (variable, _) => Apply(variable));
        if (binding is null)
        {
            row.VariableAction(action, null);
            return false;
        }
        var label = current is null ? UiLanguage.Get("Missing") : $"{current.Name}  ·  {VariablePreview(current)}";
        var locate = new Button
        {
            Name = "BoundVariable", Tag = binding.VariableId, Content = InspectorRow.Description(label),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
            Classes = { "flat" }, Padding = new(5, 2)
        };
        UiLanguage.Bind(locate, AutomationProperties.NameProperty, "BoardLocate");
        locate.Click += (_, _) => Locate();
        var remove = WorkbenchIcon.Button("Close", "BoardUnbind", Unbind);
        remove.Name = "UnbindTimelineVariable";
        Grid.SetColumn(remove, 1);
        row.VariableAction(action, new Grid { ColumnDefinitions = new("*,Auto"), Children = { locate, remove } });
        return true;
    }
}
