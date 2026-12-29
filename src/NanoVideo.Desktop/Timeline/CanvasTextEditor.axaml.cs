using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class CanvasTextEditor : UserControl
{
    public event Action<TextDraft>? Committed;

    public CanvasTextEditor()
    {
        InitializeComponent();
        ContentInput.LostFocus += (_, _) => Finish(true);
        ContentInput.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape || e.Key == Key.Enter && !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            {
                e.Handled = true;
                Finish(e.Key == Key.Enter);
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    public void Begin(TextDraft draft)
    {
        DataContext = draft;
        IsVisible = true;
        // 首次显示时，等输入框加入可视树后再聚焦。
        Dispatcher.UIThread.Post(() =>
        {
            if (DataContext == draft)
            {
                ContentInput.Focus();
                ContentInput.SelectAll();
            }
        }, DispatcherPriority.Input);
    }

    private void Finish(bool apply)
    {
        if (DataContext is not TextDraft draft)
        {
            return;
        }
        // 隐藏会触发失焦，先解除草稿绑定以免重复提交。
        DataContext = null;
        IsVisible = false;
        if (apply)
        {
            Committed?.Invoke(draft);
        }
    }
}
