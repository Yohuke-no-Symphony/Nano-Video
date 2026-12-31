using Avalonia.Controls;
using Avalonia.Layout;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed class CompositionFieldPicker : UserControl
{
    public CompositionFieldPicker(CompositionField[] fields, CompositionAddress? selected, Action<CompositionField> choose)
    {
        var groups = fields.GroupBy(f => f.Address with { Target = f.Address.Target with { Property = "" } })
            .Select(group => group.ToArray()).ToArray();
        var names = groups.Select(group => group[0].Owner).ToArray();
        var duplicates = names.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        var index = Array.FindIndex(groups, g => g.Any(f => f.Address == selected));
        var owner = new ComboBox
        {
            Name = "CompositionOwner", HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = names.Select((n, i) => duplicates.Contains(n) ? $"{n} · {i + 1}" : n).ToArray(),
            SelectedIndex = index < 0 ? 0 : index
        };
        var property = new ComboBox { Name = "CompositionProperty", HorizontalAlignment = HorizontalAlignment.Stretch };
        void ShowGroup()
        {
            if (owner.SelectedIndex < 0)
            {
                return;
            }
            var group = groups[owner.SelectedIndex];
            ToolTip.SetTip(owner, group[0].Owner);
            property.ItemsSource = group.Select(Label).ToArray();
            property.SelectedIndex = Math.Max(0, Array.FindIndex(group, f => f.Address == selected));
        }
        owner.SelectionChanged += (_, _) => ShowGroup();
        property.SelectionChanged += (_, _) =>
        {
            if (owner.SelectedIndex >= 0 && property.SelectedIndex >= 0)
            {
                var field = groups[owner.SelectedIndex][property.SelectedIndex];
                selected = field.Address;
                choose(field);
            }
        };
        Content = new StackPanel
        {
            Spacing = 5,
            Children =
            {
                new InspectorRow(UiLanguage.Resource("CompositionOwner"), owner),
                new InspectorRow(UiLanguage.Resource("CompositionProperty"), property)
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
