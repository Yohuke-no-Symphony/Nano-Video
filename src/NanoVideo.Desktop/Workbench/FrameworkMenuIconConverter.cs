using System.Globalization;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;

namespace NanoVideo.Desktop.Workbench;

internal sealed class FrameworkMenuIconConverter : IMultiValueConverter
{
    // Dock supplies the same command wrapper for each action. Its localized headers follow UiLanguage.
    private static readonly (string Resource, string Icon)[] dockActions =
    [
        ("ToolChromeControlFloatString", "Float"),
        ("ToolTabStripItemFloatAllString", "FloatAll"),
        ("ToolChromeControlDockString", "Dock"),
        ("ToolChromeControlDockAsDocumentString", "File"),
        ("ToolChromeControlAutoHideString", "Unpin"),
        ("ToolChromeControlCloseString", "Close"),
        ("ToolPinItemControlShowString", "Eye")
    ];

    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values is [KeyGesture gesture, _, _])
        {
            if (gesture.Equals(TextBox.CutGesture))
            {
                return WorkbenchMenu.Icon("Split");
            }
            if (gesture.Equals(TextBox.CopyGesture))
            {
                return WorkbenchMenu.Icon("Copy");
            }
            if (gesture.Equals(TextBox.PasteGesture))
            {
                return WorkbenchMenu.Icon("Paste");
            }
        }
        if (values is [_, WorkbenchTool, string header])
        {
            foreach (var (resource, icon) in dockActions)
            {
                if (header == UiLanguage.Get(resource))
                {
                    return WorkbenchMenu.Icon(icon);
                }
            }
        }
        return null;
    }
}
