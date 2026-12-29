using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;

namespace NanoVideo.Desktop.Source;

internal sealed partial class SubclipBrowser : UserControl
{
    private PointerPressedEventArgs? pressed;
    private Point origin;
    private SubclipEntry? drag;

    public SubclipBrowser(SubclipBrowserViewModel model)
    {
        Model = model;
        InitializeComponent();
        DataContext = model;
        AddHandler(KeyDownEvent, KeyPressed, RoutingStrategies.Tunnel);
        Ranges.AddHandler(PointerPressedEvent, StartDrag, RoutingStrategies.Tunnel, true);
        Ranges.AddHandler(PointerReleasedEvent, (_, _) => pressed = null, RoutingStrategies.Tunnel, true);
        Ranges.AddHandler(PointerMovedEvent, Drag, RoutingStrategies.Tunnel, true);
        Ranges.DoubleTapped += (_, e) =>
        {
            if (Row(e.Source) is { Available: true } entry)
            {
                Requested?.Invoke("ProjectPreview", entry.Item);
            }
        };
    }

    internal SubclipBrowserViewModel Model { get; }
    internal event Action<string, NamedSubclip?>? Requested;

    internal void BeginSearch()
    {
        Filter.Focus();
        if (Model.Selected is { } selected)
        {
            Ranges.ScrollIntoView(selected);
        }
    }

    private void KeyPressed(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || !Filter.IsKeyboardFocusWithin && !Ranges.IsKeyboardFocusWithin)
        {
            return;
        }
        if (e.Key == Key.Enter && Model.CanPreview)
        {
            Requested?.Invoke("ProjectPreview", Model.Selected!.Item);
            e.Handled = true;
        }
        else if (e.Key is Key.Down or Key.Up && Filter.IsKeyboardFocusWithin && Model.HasItems)
        {
            Ranges.SelectedIndex = Math.Clamp(Ranges.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, Model.Entries.Length - 1);
            Ranges.ScrollIntoView(Ranges.SelectedIndex);
            e.Handled = true;
        }
        else if (e.Key == Key.F2 && Model.Selected is { } selected)
        {
            Requested?.Invoke("SourceRename", selected.Item);
            e.Handled = true;
        }
    }

    private static SubclipEntry? Row(object? source) =>
        (source as Visual)?.GetSelfAndVisualAncestors().OfType<ListBoxItem>().FirstOrDefault()?.DataContext as SubclipEntry;

    private void StartDrag(object? sender, PointerPressedEventArgs e)
    {
        pressed = null;
        if (e.GetCurrentPoint(Ranges).Properties.IsLeftButtonPressed && Row(e.Source) is { Available: true } entry)
        {
            drag = entry;
            pressed = e;
            origin = e.GetPosition(Ranges);
        }
    }

    private async void Drag(object? sender, PointerEventArgs e)
    {
        if (pressed is not { } start || drag is not { } entry || !e.GetCurrentPoint(Ranges).Properties.IsLeftButtonPressed ||
            ((Vector)(e.GetPosition(Ranges) - origin)).Length < 5)
        {
            return;
        }
        pressed = null;
        e.Handled = true;
        if (await SourceDrag.StartAsync(start, Model.Asset, entry.Item.Selection) != DragDropEffects.None)
        {
            Requested?.Invoke("Close", null);
        }
    }

    private void OpenOriginal(object? sender, RoutedEventArgs e) => Requested?.Invoke("Original", null);
    private void OpenRange(object? sender, RoutedEventArgs e) => Requested?.Invoke("ProjectPreview", Model.Selected!.Item);
    private void RenameRange(object? sender, RoutedEventArgs e) => Requested?.Invoke("SourceRename", Model.Selected!.Item);
    private void DuplicateRange(object? sender, RoutedEventArgs e) => Requested?.Invoke("SourceDuplicate", Model.Selected!.Item);
    private void RemoveRange(object? sender, RoutedEventArgs e) => Requested?.Invoke("SourceRemove", Model.Selected!.Item);
}
