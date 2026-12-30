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
    private readonly Button field;
    private readonly Grid fieldContent = new() { ColumnDefinitions = new("Auto,*") };
    private readonly TextBlock label;
    private readonly Button browse;
    private readonly TextBlock hint;
    private readonly Func<AssetTreeRow, string?> rejection;
    private readonly Func<AssetTreeRow, bool> assign;
    private readonly UiLabel action;
    private Action<int>? showPreview;
    private Func<int, AssetChoice> describe;
    private Func<bool> current;
    private Func<Window, AssetChoice[], int, Task<AssetChoice?>>? choose;
    private readonly IReadOnlyCollection<string>? allowedTypes;

    internal event Action<int>? ReferenceConfirmed;

    public AssetReferencePicker(ComboBox picker, UiLabel action, Func<bool> current,
        Func<int, string, AssetChoice> describe, IReadOnlyCollection<string>? allowedTypes, Func<AssetTreeRow, string?> rejection,
        Func<AssetTreeRow, bool> assign, Action ping)
    {
        this.current = current;
        this.describe = index => describe(index, LabelAt(index));
        this.allowedTypes = allowedTypes;
        this.action = action;
        this.rejection = rejection;
        this.assign = assign;
        Picker = picker;
        if (picker.ItemsSource is string[])
        {
            picker.ItemTemplate = new FuncDataTemplate<string>((label, _) =>
                new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis });
        }
        label = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
        };
        Grid.SetColumn(label, 1);
        fieldContent.Children.Add(label);
        field = new Button
        {
            Name = "AssetPreviewField", Padding = new(8, 3), MinWidth = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = fieldContent
        };
        UiLanguage.Bind(field, AutomationProperties.HelpTextProperty, "InspectorLocate");
        field.Click += (_, _) => ping();
        field.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.ClickCount == 2 && e.GetCurrentPoint(field).Properties.IsLeftButtonPressed)
            {
                // Consume the second press before Button can issue another ping on release.
                e.Handled = true;
                OpenRequested?.Invoke();
            }
        }, RoutingStrategies.Tunnel);
        picker.IsVisible = false;
        picker.SelectionChanged += (_, _) => Refresh();
        picker.PropertyChanged += (_, e) =>
        {
            if (e.Property == ComboBox.PlaceholderTextProperty)
            {
                Refresh();
            }
        };
        Refresh();
        browse = new Button
        {
            Name = "BrowseAsset", Classes = { "tool" }, Padding = new(2),
            Content = new PathIcon { Width = 14, Height = 14, Data = StreamGeometry.Parse(
                "M 7,0 A 7,7 0 1 0 7,14 A 7,7 0 1 0 7,0 M 7,1.6 A 5.4,5.4 0 1 0 7,12.4 A 5.4,5.4 0 1 0 7,1.6 M 7,5 A 2,2 0 1 0 7,9 A 2,2 0 1 0 7,5") }
        };
        UiLanguage.Bind(browse, ToolTip.TipProperty, "InspectorSelectAsset");
        UiLanguage.Bind(browse, AutomationProperties.NameProperty, "InspectorSelectAsset");
        browse.Click += Open;
        Grid.SetColumn(browse, 1);
        hint = new TextBlock { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        highlight = new Border
        {
            Name = "AssetDropHint", IsVisible = false, IsHitTestVisible = false, Padding = new(6, 2),
            BorderThickness = new(1), CornerRadius = new(4), Background = Brush.Parse("#182426"), Child = hint
        };
        Grid.SetColumnSpan(highlight, 2);
        Content = new Grid { ColumnDefinitions = new("*,Auto"), Children = { picker, field, browse, highlight } };
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, OnDrag, RoutingStrategies.Bubble, true);
        AddHandler(DragDrop.DropEvent, OnDrag, RoutingStrategies.Bubble, true);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => highlight.IsVisible = false, RoutingStrategies.Bubble, true);
        DetachedFromVisualTree += (_, _) => highlight.IsVisible = false;
    }

    internal ComboBox Picker { get; }
    internal event Action? OpenRequested;

    internal string LabelAt(int index) => index < 0 ? Picker.PlaceholderText ?? "" :
        (Picker.Items[index] is ComboBoxItem item ? item.Content : Picker.Items[index])?.ToString() ?? "";

    private void Refresh()
    {
        var index = Picker.SelectedIndex;
        if (showPreview is not null)
        {
            showPreview(index);
        }
        else
        {
            label.Text = LabelAt(index);
        }
        label.Opacity = index < 0 ? .65 : 1;
        AutomationProperties.SetName(field, label.Text);
    }

    internal void EnablePreview(Func<int, AssetChoice> describe, Func<bool> current,
        Func<Window, AssetChoice[], int, Task<AssetChoice?>> choose)
    {
        this.describe = describe;
        this.current = current;
        this.choose = choose;
        EnablePreview();
    }

    internal void EnablePreview()
    {
        var compact = choose is not null;
        var thumbnail = new AssetThumbnail { Stretch = Stretch.Uniform, DecodeWidth = 96 };
        var icon = new WorkbenchIcon { Width = compact ? 15 : 20, Height = compact ? 15 : 20, Classes = { "asset" } };
        icon.Bind(IsVisibleProperty, thumbnail.GetObservable(Image.SourceProperty, source => source is null));
        var preview = new Border
        {
            Width = compact ? 16 : 40, Height = compact ? 18 : 34, CornerRadius = new(3),
            Background = compact ? null : Brush.Parse("#141719"),
            ClipToBounds = true, Child = new Panel { Children = { icon, thumbnail } }
        };
        field.Padding = new(4, 3, 8, 3);
        fieldContent.ColumnSpacing = compact ? 5 : 8;
        fieldContent.Children.Insert(0, preview);
        showPreview = index =>
        {
            var item = describe(index);
            thumbnail.DataContext = item;
            icon.Kind = item.Icon;
            label.Text = item.Name;
            ToolTip.SetTip(field, item.HasDetail ? item.Detail : item.Name);
        };
        Refresh();
    }

    private async void Open(object? sender, RoutedEventArgs e)
    {
        if (!IsEffectivelyEnabled || !current() || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }
        var original = Picker.SelectedIndex;
        var choices = Enumerable.Range(0, Picker.ItemCount).Select(describe).ToArray();
        var selected = choose is null
            ? await new AssetSelectionWindow(new(choices, original, allowedTypes)).ShowDialog<AssetChoice?>(owner)
            : await choose(owner, choices, original);
        if (selected is { Available: true, Index: >= 0 } && current() && IsEffectivelyEnabled &&
            Picker.SelectedIndex == original && selected.Index < Picker.ItemCount &&
            describe(selected.Index) is { Available: true } active && active.SameValue(selected))
        {
            if (original == selected.Index && selected.Kind == AssetChoiceKind.Reference)
            {
                // Explicitly selecting the effective inherited reference can create a local override.
                ReferenceConfirmed?.Invoke(original);
            }
            else
            {
                Picker.SelectedIndex = selected.Index;
            }
        }
    }

    private void OnDrag(object? sender, DragEventArgs e)
    {
        if (e.DataTransfer.Contains(InspectorCard.Format))
        {
            return;
        }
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
