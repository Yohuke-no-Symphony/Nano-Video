using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class MaterialInstanceCard : UserControl
{
    internal MaterialInstanceCard(Guid effectId, UiLabel title, UiLabel owner, bool expanded, InspectorMenu menu,
        Action<StackPanel> populate, Action<bool> remember, bool defer)
    {
        InitializeComponent();
        EffectId = effectId;
        AutomationProperties.SetAutomationId(this, $"Material-{effectId:N}");
        var summary = new UiLabel(() => $"{UiLanguage.Get("MaterialInstanceTitle")} · {owner}");
        Section.Configure(title, summary, expanded, menu.Trigger);
        Section.ExpansionChanged += open =>
        {
            remember(open);
            if (open)
            {
                populate(Fields);
            }
            else
            {
                Fields.Collapse();
            }
        };
        if (expanded)
        {
            Fields.Populate(populate, defer);
        }
    }

    internal Guid EffectId { get; }

    internal bool IsExpanded
    {
        get => Section.IsExpanded;
        set
        {
            Section.IsExpanded = value;
            if (value)
            {
                Fields.EnsurePopulated();
            }
        }
    }

    internal void LockFields() => Fields.IsEnabled = false;
}
