using Avalonia.Controls;
using Avalonia.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rigs;

internal sealed partial class RigPreviewTarget : UserControl
{
    private ProjectResource[] choices = [];
    private Guid original;
    private bool updating;
    private ComboBox? picker;

    public RigPreviewTarget()
    {
        InitializeComponent();
        RigPreviewReset.Click += (_, _) => Selected?.Invoke(original);
    }

    internal event Action<Guid>? Selected;

    internal void SetChoices(ProjectResource[] rigs, Guid source, AssetReferencePicker field)
    {
        if (picker is not null)
        {
            picker.SelectionChanged -= Pick;
        }
        choices = rigs;
        original = source;
        Reference.Child = field;
        picker = field.Picker;
        picker.SelectionChanged += Pick;
    }

    internal void Select(Guid rig, bool missing)
    {
        if (picker is null)
        {
            return;
        }
        updating = true;
        try
        {
            picker.SelectedIndex = Array.FindIndex(choices, item => item.Id == rig);
            MissingTarget.IsVisible = missing;
            RigPreviewReset.IsEnabled = missing || rig != original;
        }
        finally
        {
            updating = false;
        }
    }

    private void Pick(object? sender, SelectionChangedEventArgs args)
    {
        if (!updating && picker is not null && choices.ElementAtOrDefault(picker.SelectedIndex) is { } rig)
        {
            Selected?.Invoke(rig.Id);
        }
    }

    internal void AcceptDrop(Control area, Func<AssetTreeRow, bool> current)
    {
        DragDrop.SetAllowDrop(area, true);
        area.AddHandler(DragDrop.DragOverEvent, Drag);
        area.AddHandler(DragDrop.DropEvent, Drag);
        area.AddHandler(DragDrop.DragLeaveEvent, (_, _) => Highlight(false));
        void Highlight(bool active)
        {
            if (active != area.Classes.Contains("rigDrop"))
            {
                area.Classes.Set("rigDrop", active);
                area.InvalidateVisual();
            }
        }
        void Drag(object? sender, DragEventArgs e)
        {
            if (AssetTreeView.DraggedRows(e) is not { Length: > 0 } rows)
            {
                return;
            }
            e.Handled = true;
            var valid = IsEffectivelyEnabled && rows is [{ Missing: false, Extension: ".nvrig" } row] &&
                current(row) && choices.Any(r => r.Id == row.Id);
            e.DragEffects = valid ? DragDropEffects.Copy : DragDropEffects.None;
            var dropping = e.RoutedEvent == DragDrop.DropEvent;
            Highlight(valid && !dropping);
            if (valid && dropping)
            {
                Selected?.Invoke(rows[0].Id);
            }
        }
    }
}
