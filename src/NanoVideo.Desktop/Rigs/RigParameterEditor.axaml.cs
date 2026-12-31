using Avalonia.Controls;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rigs;

internal sealed partial class RigParameterEditor : UserControl
{
    public RigParameterEditor()
    {
        InitializeComponent();
        foreach (var editor in new[] { RigInputValue, RigInputTime, RigInputKey })
        {
            editor.DragStarted += () => BeginDrag?.Invoke();
            editor.DragFinished += commit => EndDrag?.Invoke(commit);
        }
        AttachedToVisualTree += (_, _) => UiLanguage.Changed += UpdateLabels;
        DetachedFromVisualTree += (_, _) => UiLanguage.Changed -= UpdateLabels;
    }

    internal Action? BeginDrag { get; init; }
    internal Action<bool>? EndDrag { get; init; }

    private void UpdateLabels() => (DataContext as RigParameterEditorViewModel)?.RefreshLanguage();
}
