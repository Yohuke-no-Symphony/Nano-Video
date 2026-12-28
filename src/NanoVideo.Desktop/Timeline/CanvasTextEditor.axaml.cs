using Avalonia.Controls;
using Avalonia.Input;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class CanvasTextEditor : UserControl
{
    public event Action<bool>? Finished;

    public CanvasTextEditor()
    {
        InitializeComponent();
        ContentInput.LostFocus += (_, _) =>
        {
            if (IsVisible)
            {
                Finished?.Invoke(true);
            }
        };
        ContentInput.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape || e.Key == Key.Enter && !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            {
                e.Handled = true;
                Finished?.Invoke(e.Key == Key.Enter);
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    public void Begin(TextDraft draft)
    {
        DataContext = draft;
        IsVisible = true;
        ContentInput.Focus();
        ContentInput.SelectAll();
    }
}
