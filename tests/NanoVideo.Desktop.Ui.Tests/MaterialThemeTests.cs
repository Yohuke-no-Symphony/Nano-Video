using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.VisualTree;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Rendering;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class MaterialThemeTests
{
    [AvaloniaFact]
    public void DisabledMaterialInputsUseWorkbenchColorsAndRestoreTheEditableState()
    {
        var property = new ShaderProperty("offset", "float2", "Offset", "", "float2", [.2f, .5f], null, null);
        var row = new MaterialParameterRow(property, true, false, () => { });
        var x = new TextBox { Text = "0.2" };
        var y = new TextBox { Text = "0.5" };
        row.Editor.Children.Add(new VectorEditor(x, y));
        var other = new TextBox { Text = "Other", IsEnabled = false };
        var window = new Window { Content = new StackPanel { Children = { row, other } } };
        try
        {
            window.Show();
            using var initial = window.CaptureRenderedFrame();
            var active = Colors(x);
            var unrelated = Colors(other);
            row.IsEnabled = false;
            using var disabled = window.CaptureRenderedFrame();
            var expected = (Color.Parse("#242629"), Color.Parse("#34373B"), Color.Parse("#ABB4B9"));
            Assert.Equal(expected, Colors(x));
            Assert.Equal(expected, Colors(y));
            Assert.NotEqual(active, expected);
            Assert.Equal(unrelated, Colors(other));
            row.IsEnabled = true;
            using var edited = window.CaptureRenderedFrame();
            Assert.Equal(active, Colors(x));
            Assert.Equal(active, Colors(y));
        }
        finally
        {
            window.Close();
        }
    }

    private static (Color Background, Color Border, Color Foreground) Colors(TextBox input)
    {
        var border = Assert.Single(input.GetVisualDescendants().OfType<Border>(), b => b.Name == "PART_BorderElement");
        var text = Assert.Single(input.GetVisualDescendants().OfType<TextPresenter>());
        return (Assert.IsAssignableFrom<ISolidColorBrush>(border.Background).Color,
            Assert.IsAssignableFrom<ISolidColorBrush>(border.BorderBrush).Color,
            Assert.IsAssignableFrom<ISolidColorBrush>(text.Foreground).Color);
    }
}
