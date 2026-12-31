using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace NanoVideo.Desktop.Workbench;

internal sealed class InspectorMenu
{
    private readonly MenuFlyout flyout = new();

    internal InspectorMenu(string name)
    {
        Trigger = new Button
        {
            Name = name, Classes = { "tool" }, Content = WorkbenchMenu.Icon("More"),
            Flyout = flyout, IsVisible = false
        };
        UiLanguage.Bind(Trigger, ToolTip.TipProperty, "ShortcutAction");
        UiLanguage.Bind(Trigger, AutomationProperties.NameProperty, "ShortcutAction");
    }

    internal Button Trigger { get; }

    internal MenuItem Add(string icon, string key, Action? execute, params object[] args) =>
        Insert(flyout.Items.Count, icon, key, execute, args);

    internal MenuItem Insert(int index, string icon, string key, Action? execute, params object[] args)
    {
        var item = WorkbenchMenu.Item(icon, "", execute is null ? null : () =>
        {
            // Selection and lock state can change after the menu opens.
            if (Trigger.IsAttachedToVisualTree() && Trigger.IsEffectivelyEnabled && Trigger.IsEffectivelyVisible)
            {
                execute();
            }
        });
        item.Name = key;
        UiLanguage.Bind(item, MenuItem.HeaderProperty, key, args);
        flyout.Items.Insert(index, item);
        Trigger.IsVisible = true;
        return item;
    }

    internal void Append(Control item)
    {
        flyout.Items.Add(item);
        Trigger.IsVisible = true;
    }

    internal void Remove(MenuItem item)
    {
        item.Command = null;
        flyout.Items.Remove(item);
        if (flyout.Items.Count == 0)
        {
            flyout.Hide();
            Trigger.IsVisible = false;
        }
    }
}
