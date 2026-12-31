using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Timeline;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class AssetReferencePicker : UserControl
{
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
        InitializeComponent();
        this.current = current;
        this.describe = index => describe(index, LabelAt(index));
        this.allowedTypes = allowedTypes;
        this.action = action;
        this.rejection = rejection;
        this.assign = assign;
        Picker = picker;
        if (picker.ItemsSource is string[])
        {
            picker.ItemTemplate = (IDataTemplate)Resources["Choice"]!;
        }
        LayoutGrid.Children.Insert(0, picker);
        AssetIcon.Bind(IsVisibleProperty, Thumbnail.GetObservable(Image.SourceProperty, source => source is null));
        AssetPreviewField.Click += (_, _) => ping();
        AssetPreviewField.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.ClickCount == 2 && e.GetCurrentPoint(AssetPreviewField).Properties.IsLeftButtonPressed)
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
        BrowseAsset.Click += Open;
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, OnDrag, RoutingStrategies.Bubble, true);
        AddHandler(DragDrop.DropEvent, OnDrag, RoutingStrategies.Bubble, true);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => AssetDropHint.IsVisible = false, RoutingStrategies.Bubble, true);
        DetachedFromVisualTree += (_, _) => AssetDropHint.IsVisible = false;
    }

    internal ComboBox Picker { get; }
    internal event Action? OpenRequested;
    internal Func<TimelineObjectDrag, bool, string?>? TimelineDrop { get; init; }

    internal string LabelAt(int index) => index < 0 ? Picker.PlaceholderText ?? "" :
        (Picker.Items[index] is ComboBoxItem item ? item.Content : Picker.Items[index])?.ToString() ?? "";

    internal void TrackFileNames(AssetTreeViewModel assets)
    {
        var displayed = assets.ShowFileExtensions;
        void UpdateCaption()
        {
            if (displayed != assets.ShowFileExtensions)
            {
                displayed = assets.ShowFileExtensions;
                Refresh();
            }
        }
        AttachedToVisualTree += (_, _) =>
        {
            assets.FileNamesChanged += UpdateCaption;
            UpdateCaption();
        };
        DetachedFromVisualTree += (_, _) => assets.FileNamesChanged -= UpdateCaption;
    }

    private void Refresh()
    {
        var index = Picker.SelectedIndex;
        if (showPreview is not null)
        {
            showPreview(index);
        }
        else
        {
            Caption.Text = LabelAt(index);
        }
        Caption.Opacity = index < 0 ? .65 : 1;
        AutomationProperties.SetName(AssetPreviewField, Caption.Text);
    }

    internal void EnablePreview(Func<int, AssetChoice> describe, Func<bool> current,
        Func<Window, AssetChoice[], int, Task<AssetChoice?>> choose)
    {
        this.describe = describe;
        this.current = current;
        this.choose = choose;
        EnablePreview();
    }

    internal void EnablePreview(bool compact = false, bool thumbnail = true, Control? details = null)
    {
        compact |= choose is not null;
        Preview.IsVisible = true;
        Preview.Width = compact ? 16 : 40;
        Preview.Height = compact ? 18 : 34;
        if (!compact)
        {
            Preview.Bind(Border.BackgroundProperty, new DynamicResourceExtension("WorkbenchBackground"));
        }
        AssetIcon.Width = AssetIcon.Height = compact ? 15 : 20;
        AssetPreviewField.Padding = new(4, 3, 8, 3);
        FieldContent.ColumnSpacing = compact ? 5 : 8;
        showPreview = index =>
        {
            var item = describe(index);
            Preview.DataContext = thumbnail ? item : item with { Preview = null };
            Caption.Text = item.Name;
            ToolTip.SetTip(AssetPreviewField, details is not null ? details : item.HasDetail ? item.Detail : item.Name);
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
        var timeline = e.DataTransfer.TryGetValue(TimelineObjectDrag.Format);
        var rows = AssetTreeView.DraggedRows(e);
        var error = !IsEffectivelyEnabled ? UiLanguage.Get("InspectorFieldLocked") :
            timeline is not null ? TimelineDrop is null ? UiLanguage.Get("PickerIncompatible") : TimelineDrop(timeline, dropping) :
            e.DataTransfer.Contains(SourceDrag.Format) ? UiLanguage.Get("InspectorWholeAsset") :
            rows.Length != 1 ? UiLanguage.Get("InspectorOneAsset") :
            rejection(rows[0]);
        AssetDropHint.IsVisible = !dropping;
        if (!dropping)
        {
            Hint.Text = error ?? action.ToString();
            var palette = new WorkbenchPalette(this);
            AssetDropHint.BorderBrush = Hint.Foreground = error is null ? palette.Accent : palette.Brush("Warning", Brushes.OrangeRed);
        }
        if (error is null && (!dropping || timeline is not null || assign(rows[0])))
        {
            e.DragEffects = DragDropEffects.Copy;
        }
    }
}
