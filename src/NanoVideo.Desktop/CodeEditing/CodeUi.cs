using Avalonia.Media;
using AvaloniaEdit;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.CodeEditing;

internal static class CodeUi
{
    internal static IBrush Text => WorkbenchTheme.Brush("WorkbenchText");
    internal static IBrush Muted => WorkbenchTheme.Brush("WorkbenchMuted");
    internal static IBrush Accent => WorkbenchTheme.Brush("WorkbenchAccent");
    internal static IBrush Error => WorkbenchTheme.Brush("WorkbenchError");
    internal static IBrush Warning => WorkbenchTheme.Brush("WorkbenchWarning");
    internal static IBrush Success => WorkbenchTheme.Brush("WorkbenchSuccess");

    internal static void Refresh(TextEditor editor)
    {
        var area = editor.TextArea;
        area.SelectionBrush = WorkbenchTheme.Brush("WorkbenchMenuPressed");
        area.CaretBrush = Accent;
        area.TextView.CurrentLineBackground = WorkbenchTheme.Brush("WorkbenchHover");
        area.TextView.Redraw();
    }
}
