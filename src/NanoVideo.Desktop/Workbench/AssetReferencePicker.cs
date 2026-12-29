using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Timeline;

namespace NanoVideo.Desktop.Workbench;

internal sealed class AssetReferencePicker : UserControl
{
    private readonly Border highlight;
    private readonly TextBlock hint;
    private readonly Func<AssetTreeRow, string?> rejection;
    private readonly Func<AssetTreeRow, bool> assign;
    private readonly UiLabel action;

    public AssetReferencePicker(ComboBox picker, UiLabel action, Func<AssetTreeRow, string?> rejection,
        Func<AssetTreeRow, bool> assign)
    {
        this.action = action;
        this.rejection = rejection;
        this.assign = assign;
        Picker = picker;
        if (picker.ItemsSource is string[])
        {
            picker.ItemTemplate = new FuncDataTemplate<string>((label, _) =>
                new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis });
        }
        var browse = new Button
        {
            Name = "BrowseAsset", Classes = { "tool" }, MinWidth = 0, Width = 22, Height = 24, Padding = new(2),
            Content = new PathIcon { Width = 14, Height = 14, Data = StreamGeometry.Parse(
                "M 7,0 A 7,7 0 1 0 7,14 A 7,7 0 1 0 7,0 M 7,1.6 A 5.4,5.4 0 1 0 7,12.4 A 5.4,5.4 0 1 0 7,1.6 M 7,5 A 2,2 0 1 0 7,9 A 2,2 0 1 0 7,5") }
        };
        UiLanguage.Bind(browse, ToolTip.TipProperty, "InspectorSelectAsset");
        UiLanguage.Bind(browse, AutomationProperties.NameProperty, "InspectorSelectAsset");
        browse.Click += (_, _) =>
        {
            picker.Focus();
            picker.IsDropDownOpen = true;
        };
        Grid.SetColumn(browse, 1);
        hint = new TextBlock { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        highlight = new Border
        {
            Name = "AssetDropHint", IsVisible = false, IsHitTestVisible = false, Padding = new(6, 2),
            BorderThickness = new(1), CornerRadius = new(4), Background = Brush.Parse("#182426"), Child = hint
        };
        Grid.SetColumnSpan(highlight, 2);
        Content = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 2, Children = { picker, browse, highlight } };
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, OnDrag, RoutingStrategies.Bubble, true);
        AddHandler(DragDrop.DropEvent, OnDrag, RoutingStrategies.Bubble, true);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => highlight.IsVisible = false, RoutingStrategies.Bubble, true);
        DetachedFromVisualTree += (_, _) => highlight.IsVisible = false;
    }

    internal ComboBox Picker { get; }

    private void OnDrag(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        e.DragEffects = DragDropEffects.None;
        var dropping = e.RoutedEvent == DragDrop.DropEvent;
        var rows = AssetTreeView.DraggedRows(e);
        var error = e.DataTransfer.Contains(SourceDrag.Format) ? UiLanguage.Get("InspectorWholeAsset") :
            rows.Length != 1 ? UiLanguage.Get("InspectorOneAsset") :
            !IsEffectivelyEnabled ? UiLanguage.Get("InspectorFieldLocked") : rejection(rows[0]);
        highlight.IsVisible = !dropping;
        if (!dropping)
        {
            hint.Text = error ?? action.ToString();
            highlight.BorderBrush = hint.Foreground = Brush.Parse(error is null ? "#73D8C1" : "#F39D86");
        }
        if (error is null && (!dropping || assign(rows[0])))
        {
            e.DragEffects = DragDropEffects.Copy;
        }
    }
}
