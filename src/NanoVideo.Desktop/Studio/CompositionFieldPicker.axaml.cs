using Avalonia.Controls;
using Avalonia.Layout;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class CompositionFieldPicker : UserControl
{
    public CompositionFieldPicker(CompositionField[] fields, CompositionAddress? selected, Action<CompositionField> choose)
    {
        InitializeComponent();
        var groups = fields.GroupBy(f => f.Address with { Target = f.Address.Target with { Property = "" } })
            .Select(group => group.ToArray()).ToArray();
        var names = groups.Select(group => group[0].Owner).ToArray();
        var duplicates = names.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        var index = Array.FindIndex(groups, g => g.Any(f => f.Address == selected));
        CompositionOwner.ItemsSource = names.Select((n, i) => duplicates.Contains(n) ? $"{n} · {i + 1}" : n).ToArray();
        CompositionOwner.SelectedIndex = index < 0 ? 0 : index;
        void ShowGroup()
        {
            if (CompositionOwner.SelectedIndex < 0)
            {
                return;
            }
            var group = groups[CompositionOwner.SelectedIndex];
            ToolTip.SetTip(CompositionOwner, group[0].Owner);
            CompositionProperty.ItemsSource = group.Select(Label).ToArray();
            CompositionProperty.SelectedIndex = Math.Max(0, Array.FindIndex(group, f => f.Address == selected));
        }
        CompositionOwner.SelectionChanged += (_, _) => ShowGroup();
        CompositionProperty.SelectionChanged += (_, _) =>
        {
            if (CompositionOwner.SelectedIndex >= 0 && CompositionProperty.SelectedIndex >= 0)
            {
                var field = groups[CompositionOwner.SelectedIndex][CompositionProperty.SelectedIndex];
                selected = field.Address;
                choose(field);
            }
        };
        ShowGroup();
    }

    public static string Label(CompositionField field)
    {
        if (!string.IsNullOrWhiteSpace(field.Label))
        {
            return field.Label;
        }
        var key = field.Address.Target.Property;
        var id = key switch
        {
            "AssetId" => "Project" + field.AssetKind,
            "BlendMode" => "SequenceBlend",
            "Fit" => "LayerImageFit",
            "Alignment" => "BoardHorizontal",
            "VerticalAlignment" => "BoardVertical",
            "FontAssetId" => "StyleProjectFont",
            "GradientEnd" => "LayerGradient",
            "Inverted" => "LayerMaskInvert",
            "Focus" => "SequenceFocus",
            "ShrinkToFit" => "StyleShrink",
            "WrapMode" => "StyleWrap",
            _ => new[] { "Channel" + key, "Style" + key, "Layer" + key }.FirstOrDefault(k => UiLanguage.Get(k) != k)
        };
        return id is null || UiLanguage.Get(id) == id ? key : UiLanguage.Get(id);
    }
}
