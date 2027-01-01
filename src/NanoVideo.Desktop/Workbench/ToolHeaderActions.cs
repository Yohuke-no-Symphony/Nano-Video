using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.VisualTree;
using Dock.Avalonia.Controls;
using Dock.Settings;

namespace NanoVideo.Desktop.Workbench;

internal static class ToolHeaderActions
{
    internal static void Attach(Control owner, Control actions, ContentControl inline)
    {
        // Dock keeps the title bar outside the tool body, including when hosted in a floating window.
        actions[!Control.IsEnabledProperty] = owner[!Control.IsEffectivelyEnabledProperty];
        DockProperties.SetIsDragEnabled(actions, false);
        owner.AttachedToVisualTree += (_, _) =>
        {
            var chrome = owner.FindAncestorOfType<ToolChromeControl>();
            var menu = chrome?.GetTemplateDescendants().OfType<Button>().FirstOrDefault(button => button.Name == "PART_MenuButton");
            if (menu?.Parent is StackPanel buttons)
            {
                buttons.Children.Insert(buttons.Children.IndexOf(menu), actions);
            }
            else
            {
                inline.Content = actions;
            }
        };
        owner.DetachedFromVisualTree += (_, _) =>
        {
            if (actions.Parent is StackPanel buttons)
            {
                buttons.Children.Remove(actions);
            }
            else
            {
                inline.Content = null;
            }
        };
    }
}
