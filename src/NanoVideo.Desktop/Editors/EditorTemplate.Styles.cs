using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Styling;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Editors;

internal sealed partial class EditorTemplate
{
    private void Styles(string path, XElement node, Control control)
    {
        Check(path, node);
        foreach (var child in node.Elements())
        {
            switch (child.Name.LocalName)
            {
                case "StyleInclude" or "ResourceInclude":
                    Check(path, child, "Source");
                    try
                    {
                        Read(path, child.Attribute("Source")?.Value ?? "", (file, root) =>
                        {
                            if (root.Name.LocalName is not ("Styles" or "ResourceDictionary"))
                            {
                                throw Invalid(file, root);
                            }
                            Styles(file, root, control);
                            return true;
                        });
                    }
                    catch (InvalidDataException error)
                    {
                        throw Invalid(path, child, error.Message);
                    }
                    break;
                case "ResourceDictionary" or "Styles" or "Styles.Resources" or "ResourceDictionary.MergedDictionaries":
                    Styles(path, child, control);
                    break;
                case "SolidColorBrush":
                    Check(path, child, "Key", "Color");
                    var key = child.Attribute(XName.Get("Key", XAML))?.Value;
                    if (key is null || !Color.TryParse(child.Attribute("Color")?.Value ?? "", out var color))
                    {
                        throw Invalid(path, child);
                    }
                    control.Resources.Add(key, new SolidColorBrush(color));
                    break;
                case "Style":
                    control.Styles.Add(Style(path, child));
                    break;
                default:
                    throw Invalid(path, child);
            }
        }
    }

    private static Style Style(string path, XElement node)
    {
        Check(path, node, "Selector");
        var selector = node.Attribute("Selector")?.Value ?? "";
        if (!Regex.IsMatch(selector, @"^[A-Za-z]+(?:[.#:][-\w]+)*$", RegexOptions.NonBacktracking))
        {
            throw Invalid(path, node, selector);
        }
        var parts = Regex.Matches(selector, @"[.#:]?[-\w]+");
        Control target;
        try
        {
            target = Create(parts[0].Value);
        }
        catch (ArgumentException)
        {
            throw Invalid(path, node, selector);
        }
        var style = new Style(start =>
        {
            var current = start.OfType(target.StyleKey);
            foreach (var match in parts.Skip(1))
            {
                current = match.Value[0] switch
                {
                    '.' => current.Class(match.Value[1..]),
                    '#' => current.Name(match.Value[1..]),
                    _ => current.Class(match.Value)
                };
            }
            return current;
        });
        foreach (var setter in node.Elements())
        {
            Check(path, setter, "Property", "Value");
            if (setter.Name.LocalName != "Setter" || setter.Attribute("Property") is not { } property ||
                setter.Attribute("Value") is not { } value)
            {
                throw Invalid(path, setter);
            }
            try
            {
                var (name, parsed) = Property(target, property.Value, value.Value);
                style.Setters.Add(new Setter(name, parsed));
            }
            catch (Exception error) when (error is ArgumentException or FormatException or InvalidOperationException or OverflowException)
            {
                throw Invalid(path, setter, $"{property.Value} = {value.Value}");
            }
        }
        return style;
    }

    private static (AvaloniaProperty Property, object Value) Property(Control control, string name, string value)
    {
        double Number() => double.Parse(value, CultureInfo.InvariantCulture);
        object BrushValue()
        {
            if (value.StartsWith("{DynamicResource ", StringComparison.Ordinal) && value.EndsWith('}'))
            {
                var key = value[17..^1].Trim();
                ArgumentException.ThrowIfNullOrWhiteSpace(key);
                return new DynamicResourceExtension(key);
            }
            return Brush.Parse(value);
        }
        return (control, name) switch
        {
            (_, "Width") => (Layoutable.WidthProperty, Number()),
            (_, "Height") => (Layoutable.HeightProperty, Number()),
            (_, "MinWidth") => (Layoutable.MinWidthProperty, Number()),
            (_, "MinHeight") => (Layoutable.MinHeightProperty, Number()),
            (_, "MaxWidth") => (Layoutable.MaxWidthProperty, Number()),
            (_, "MaxHeight") => (Layoutable.MaxHeightProperty, Number()),
            (_, "Opacity") => (Visual.OpacityProperty, Number()),
            (_, "Margin") => (Layoutable.MarginProperty, Thickness.Parse(value)),
            (_, "IsVisible") => (Visual.IsVisibleProperty, bool.Parse(value)),
            (_, "IsEnabled") => (Avalonia.Input.InputElement.IsEnabledProperty, bool.Parse(value)),
            (_, "HorizontalAlignment") => (Layoutable.HorizontalAlignmentProperty, Enum.Parse<HorizontalAlignment>(value)),
            (_, "VerticalAlignment") => (Layoutable.VerticalAlignmentProperty, Enum.Parse<VerticalAlignment>(value)),
            (ScalarEditor, "Step") when Number() > 0 && double.IsFinite(Number()) => (ScalarEditor.StepProperty, Number()),
            (ScalarEditor, "Minimum") when double.IsFinite(Number()) => (ScalarEditor.MinimumProperty, Number()),
            (ScalarEditor, "Maximum") when double.IsFinite(Number()) => (ScalarEditor.MaximumProperty, Number()),
            (ScalarEditor, "Integer") => (ScalarEditor.IntegerProperty, bool.Parse(value)),
            (WrapPanel, "Spacing" or "ItemSpacing") => (WrapPanel.ItemSpacingProperty, Number()),
            (WrapPanel, "LineSpacing") => (WrapPanel.LineSpacingProperty, Number()),
            (StackPanel, "Spacing") => (StackPanel.SpacingProperty, Number()),
            (Border, "CornerRadius") => (Border.CornerRadiusProperty, CornerRadius.Parse(value)),
            (Border, "BorderThickness") => (Border.BorderThicknessProperty, Thickness.Parse(value)),
            (Border, "BorderBrush") => (Border.BorderBrushProperty, BrushValue()),
            (Border, "Padding") => (Border.PaddingProperty, Thickness.Parse(value)),
            (TemplatedControl, "Padding") => (TemplatedControl.PaddingProperty, Thickness.Parse(value)),
            (TemplatedControl, "Foreground") => (TemplatedControl.ForegroundProperty, BrushValue()),
            (TemplatedControl, "FontSize") => (TemplatedControl.FontSizeProperty, Number()),
            (TextBlock, "Foreground") => (TextBlock.ForegroundProperty, BrushValue()),
            (TextBlock, "FontSize") => (TextBlock.FontSizeProperty, Number()),
            (TemplatedControl, "Background") => (TemplatedControl.BackgroundProperty, BrushValue()),
            (Panel, "Background") => (Panel.BackgroundProperty, BrushValue()),
            (Border, "Background") => (Border.BackgroundProperty, BrushValue()),
            _ => throw new ArgumentException(name)
        };
    }
}
