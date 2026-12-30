using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed class MaterialInstanceCard : UserControl
{
    private readonly InspectorSection section;
    private readonly StackPanel fields = new() { Spacing = 6, Margin = new(5, 2, 5, 6) };

    internal MaterialInstanceCard(Guid effectId, UiLabel title, UiLabel owner, bool expanded, InspectorMenu menu,
        Action<StackPanel> populate, Action<bool> remember)
    {
        EffectId = effectId;
        AutomationProperties.SetAutomationId(this, $"Material-{effectId:N}");
        var summary = new UiLabel(() => $"{UiLanguage.Get("MaterialInstanceTitle")} · {owner}");
        section = new(title, fields, summary, expanded, menu.Trigger);
        Content = new Border
        {
            Child = section, Padding = new(4, 0), CornerRadius = new(7), Background = Brush.Parse("#202528"),
            BorderThickness = new(1), BorderBrush = Brush.Parse("#353D40")
        };
        section.ExpansionChanged += open =>
        {
            remember(open);
            if (open)
            {
                populate(fields);
            }
            else
            {
                fields.Children.Clear();
            }
        };
        if (expanded)
        {
            populate(fields);
        }
    }

    internal Guid EffectId { get; }

    internal bool IsExpanded
    {
        get => section.IsExpanded;
        set => section.IsExpanded = value;
    }

    internal void LockFields() => fields.IsEnabled = false;
}
