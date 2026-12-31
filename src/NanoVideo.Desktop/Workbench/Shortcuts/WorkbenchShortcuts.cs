using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using AvaloniaEdit;
using NanoVideo.Desktop.Editors;
using NanoVideo.Desktop.Rigs;
using NanoVideo.Desktop.Source;

namespace NanoVideo.Desktop.Workbench;

internal sealed class WorkbenchShortcuts
{
    private readonly Dictionary<KeyGesture, WorkbenchCommand> actions = [];
    private readonly HashSet<(Window, Key)> pressed = [];

    public void Configure(IEnumerable<WorkbenchCommand> commands, IReadOnlyDictionary<string, KeyGesture?> bindings)
    {
        actions.Clear();
        foreach (var command in commands)
        {
            if (bindings[command.Id] is { } gesture)
            {
                actions.Add(gesture, command);
            }
        }
    }

    public void Attach(Window window)
    {
        window.AddHandler(InputElement.KeyDownEvent, Down, RoutingStrategies.Tunnel, true);
        window.AddHandler(InputElement.KeyUpEvent, Up, RoutingStrategies.Tunnel, true);
        window.Deactivated += Deactivate;
        window.Closed += Closed;
    }

    private void Closed(object? sender, EventArgs e)
    {
        var window = (Window)sender!;
        Deactivate(sender, e);
        window.RemoveHandler(InputElement.KeyDownEvent, Down);
        window.RemoveHandler(InputElement.KeyUpEvent, Up);
        window.Deactivated -= Deactivate;
        window.Closed -= Closed;
    }

    private void Deactivate(object? sender, EventArgs e)
    {
        pressed.RemoveWhere(pair => pair.Item1 == sender);
    }

    private void Down(object? sender, KeyEventArgs e)
    {
        var window = (Window)sender!;
        if (pressed.Contains((window, e.Key)))
        {
            e.Handled = true;
            return;
        }
        if (window.IsDialog || e.Handled || !actions.TryGetValue(new(e.Key, e.KeyModifiers), out var action))
        {
            return;
        }

        var source = window.FocusManager.GetFocusedElement() as Visual ?? e.Source as Visual;
        var ancestors = source?.GetSelfAndVisualAncestors().ToArray() ?? [];
        if (ancestors.Any(control => control is PopupRoot or MenuItem or MenuBase) || HasPopup(window))
        {
            return;
        }
        if (e.KeyModifiers == KeyModifiers.None && e.Key is Key.Space or Key.I or Key.O or Key.Left or Key.Right or Key.Home or Key.End
            && ancestors.OfType<SourcePreviewView>().Any())
        {
            return;
        }
        if (ancestors.Any(control => control is TextBox or TextEditor or NumericUpDown or AutoCompleteBox or ScriptInspectorPreview)
            && ProtectInput(e))
        {
            return;
        }
        if (e.KeyModifiers == KeyModifiers.None && e.Key is Key.Space or Key.Enter or Key.Left or Key.Right or Key.Up or Key.Down
            && ancestors.Any(control => control is TextFormatBar or TextAnchorPicker))
        {
            return;
        }
        pressed.Add((window, e.Key));
        e.Handled = true;
        if (action.Id == "Play")
        {
            if (ancestors.OfType<RigActionView>().FirstOrDefault() is { } editor)
            {
                editor.TogglePlayback();
                return;
            }
            if (ancestors.OfType<InspectorSection>().FirstOrDefault(section => section.Name == "InspectorPreview")
                is { IsExpanded: true, Body: { } body } && body.GetSelfAndVisualDescendants()
                    .OfType<InspectorPlaybackBar>().FirstOrDefault() is { DataContext: IInspectorPlayback playback })
            {
                if (playback.CanPlay)
                {
                    playback.TogglePlayback();
                }
                return;
            }
        }
        Execute(action);
    }

    private static bool ProtectInput(KeyEventArgs e)
    {
        if (e.Key is >= Key.F1 and <= Key.F24)
        {
            return false;
        }
        return (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) == 0 ||
            e.KeyModifiers.HasFlag(KeyModifiers.Alt) || e.Key is Key.Space or Key.Tab or Key.Enter or Key.Escape
            or Key.Back or Key.Delete or Key.Insert or Key.Home or Key.End or Key.Left or Key.Right or Key.Up
            or Key.Down or Key.PageDown or Key.PageUp or Key.A or Key.C or Key.V or Key.X or Key.Z or Key.Y;
    }

    private void Up(object? sender, KeyEventArgs e)
    {
        var window = (Window)sender!;
        if (!pressed.Remove((window, e.Key)))
        {
            return;
        }
        e.Handled = true;
    }

    private static bool HasPopup(Window window) => window.GetVisualDescendants().OfType<Control>().Any(c =>
        c is ComboBox { IsDropDownOpen: true } or AutoCompleteBox { IsDropDownOpen: true } or MenuBase { IsOpen: true }
            or Popup { IsOpen: true } or Button { Flyout.IsOpen: true } ||
        c.ContextMenu?.IsOpen == true || c.ContextFlyout?.IsOpen == true);

    private static void Execute(WorkbenchCommand action)
    {
        if (action.Command.CanExecute(null))
        {
            action.Command.Execute(null);
        }
    }
}
