using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class InspectorCard : UserControl
{
    internal static DataFormat<InspectorCard> Format { get; } =
        DataFormat.CreateInProcessFormat<InspectorCard>("NanoVideo.InspectorCard");
    private static readonly DataFormat<string> label =
        DataFormat.CreateStringApplicationFormat("NanoVideo.InspectorCard.Label");
    private readonly Action<StackPanel> populate;
    private InspectorMenu? menu;
    private PointerPressedEventArgs? pressed;
    private Point origin;

    public InspectorCard(Guid id, string slot, string icon, UiLabel title, string summary, bool expanded,
        Action<StackPanel> populate)
    {
        InitializeComponent();
        this.populate = populate;
        Id = id;
        Slot = slot;
        Tag = id;
        Name = "InspectorCard";
        AutomationProperties.SetAutomationId(this, $"Component-{id:N}-{slot}");
        Glyph.Kind = icon;
        title.Bind(Caption, TextBlock.TextProperty);
        title.Bind(Fold, AutomationProperties.NameProperty);
        ToolTip.SetTip(Fold, title.ToString() + (summary == "" ? "" : " · " + summary));
        Summary.Text = summary;
        Fold.SizeChanged += (_, e) =>
        {
            // Preserve the component name in narrow docks before allocating space for the summary.
            Summary.MaxWidth = e.NewSize.Width < 192 ? 0 : e.NewSize.Width * .42;
        };
        (Bar.Background, Glyph.Foreground) = icon switch
        {
            "Code" => (Brush.Parse("#333148"), Brush.Parse("#C5B7FF")),
            "ClipTransform" => (Brush.Parse("#233944"), Brush.Parse("#8DC9F3")),
            "Region" => (Brush.Parse("#3F352C"), Brush.Parse("#EEBF89")),
            "Effect" or "Transition" => (Brush.Parse("#373142"), Brush.Parse("#E2B0E2")),
            "SourceGrid" => (Brush.Parse("#3C353F"), Brush.Parse("#E7B9D4")),
            _ => (Brush.Parse("#233D39"), Brush.Parse("#84D4BE"))
        };
        Fold.IsChecked = expanded;
        Fold.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Left or Key.Right)
            {
                IsExpanded = e.Key == Key.Right;
                e.Handled = true;
            }
        };
        Fold.IsCheckedChanged += (_, _) =>
        {
            Refresh();
            ExpansionChanged?.Invoke(IsExpanded);
        };
        Refresh();
    }

    internal Guid Id { get; }
    internal string Slot { get; }
    internal event Action<bool>? ExpansionChanged;

    internal bool IsExpanded
    {
        get => Fold.IsChecked == true;
        set => Fold.IsChecked = value;
    }

    internal void AddAction(Control action) => Actions.Children.Insert(Actions.Children.Count - (menu is null ? 0 : 1), action);

    internal void SetToggle(CheckBox toggle)
    {
        Switch.Content = toggle;
        Glyph.Opacity = Caption.Opacity = toggle.IsChecked == true ? 1 : .55;
    }

    private InspectorMenu EnsureMenu()
    {
        if (menu is null)
        {
            menu = new("InspectorCardMenu");
            Actions.Children.Add(menu.Trigger);
        }
        return menu;
    }

    internal void AppendMenu(Control item) => EnsureMenu().Append(item);

    internal MenuItem AddMenu(string icon, string key, Action? execute, int? index = null) =>
        index is { } at ? EnsureMenu().Insert(at, icon, key, execute) : EnsureMenu().Add(icon, key, execute);

    internal void RemoveMenu(MenuItem item) => menu?.Remove(item);

    internal void LockFields(bool allowNavigation = false)
    {
        Actions.IsEnabled = allowNavigation;
        Fields.IsEnabled = false;
        Switch.IsEnabled = false;
    }

    private void Refresh()
    {
        Arrow.RenderTransform = new RotateTransform(IsExpanded ? 90 : 0);
        Summary.IsVisible = !IsExpanded;
        Fields.IsVisible = IsExpanded;
        if (IsExpanded)
        {
            populate(Fields);
        }
        else
        {
            // Release the detached controls and their frame subscriptions until the next expansion.
            Fields.Children.Clear();
        }
    }

    internal void AllowReorder(Func<InspectorCard, bool> accepts, Action<InspectorCard, bool> move)
    {
        ToolTip.SetTip(Fold, $"{ToolTip.GetTip(Fold)}\n{UiLanguage.Get("InspectorReorder")}");
        Fold.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.GetCurrentPoint(Fold).Properties.IsLeftButtonPressed && Actions.IsEffectivelyEnabled)
            {
                origin = e.GetPosition(Fold);
                pressed = e;
            }
        }, RoutingStrategies.Tunnel);
        Fold.PointerReleased += (_, _) => pressed = null;
        Fold.PointerCaptureLost += (_, _) => pressed = null;
        Fold.PointerMoved += async (_, e) =>
        {
            if (pressed is not { } start || !e.GetCurrentPoint(Fold).Properties.IsLeftButtonPressed ||
                ((Vector)(e.GetPosition(Fold) - origin)).Length < 4)
            {
                return;
            }
            pressed = null;
            // Release the button before the native drag so a cancelled drag cannot fold the card.
            e.Pointer.Capture(null);
            using var data = new DataTransfer();
            var item = DataTransferItem.Create(Format, this);
            item.Set(label, Caption.Text ?? Slot);
            data.Add(item);
            await DragDrop.DoDragDropAsync(start, data, DragDropEffects.Move);
        };
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, Drag);
        AddHandler(DragDrop.DropEvent, Drag);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => Insertion.IsVisible = false);

        void Drag(object? sender, DragEventArgs args)
        {
            if (args.DataTransfer.TryGetValue(Format) is not { } source)
            {
                return;
            }
            args.Handled = true;
            var valid = source != this && accepts(source);
            args.DragEffects = valid ? DragDropEffects.Move : DragDropEffects.None;
            var drop = args.RoutedEvent == DragDrop.DropEvent;
            var after = args.GetPosition(this).Y >= Bounds.Height / 2;
            Insertion.VerticalAlignment = after ? VerticalAlignment.Bottom : VerticalAlignment.Top;
            Insertion.IsVisible = valid && !drop;
            if (valid && drop)
            {
                move(source, after);
            }
        }
    }
}
