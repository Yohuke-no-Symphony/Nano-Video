using Avalonia.Controls;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class ToolLayout : Border
{
    private bool expanded = true;
    private GridLength preferred = GridLength.Auto;
    private double naturalHeight;
    private RowDefinition PreviewRow => Panes.RowDefinitions[2];

    internal ToolLayout()
    {
        InitializeComponent();
        Preview.PropertyChanged += (_, change) =>
        {
            if (change.Property == ContentControl.ContentProperty)
            {
                SizePreview();
            }
        };
        SizeChanged += (_, _) =>
        {
            if (Preview.Content is not null)
            {
                SizePreview();
            }
        };
        PreviewRow.PropertyChanged += (_, change) =>
        {
            // GridSplitter writes a pixel height. Keep that preference even when the dock gets shorter.
            if (change.Property == RowDefinition.HeightProperty && PreviewRow.Height.IsAbsolute)
            {
                preferred = PreviewRow.Height;
                SizePreview();
            }
        };
        PreviewSplitter.DoubleTapped += (_, e) =>
        {
            preferred = GridLength.Auto;
            SizePreview();
            e.Handled = true;
        };
    }

    internal void ShowPreview(Control content, UiLabel? summary, Control? action)
    {
        naturalHeight = content.Height;
        var section = new InspectorSection(UiLanguage.Resource("ProjectPreview"), content, summary, expanded, action)
        {
            Name = "InspectorPreview", Padding = new(8, 0, 8, 6)
        };
        if (action is not null)
        {
            action.IsVisible = expanded;
            section.ExpansionChanged += value => action.IsVisible = value;
        }
        section.ExpansionChanged += value =>
        {
            expanded = value;
            SizePreview();
        };
        Preview.Content = section;
    }

    private void SizePreview()
    {
        var row = PreviewRow;
        if (Preview.Content is not InspectorSection { IsExpanded: true, Body: { } content })
        {
            PreviewSplitter.IsVisible = false;
            row.MinHeight = 0;
            row.MaxHeight = double.PositiveInfinity;
            row.Height = GridLength.Auto;
            return;
        }
        PreviewSplitter.IsVisible = true;
        var height = Bounds.Height;
        var available = Math.Max(0, height - Math.Min(120, height * .3) - PreviewSplitter.MinHeight);
        row.MinHeight = Math.Min(132, Math.Min(height * .45, available));
        row.MaxHeight = available;
        content.Height = preferred.IsAuto ? naturalHeight : double.NaN;
        content.MaxHeight = preferred.IsAuto ? Math.Max(0, height * .45 - 39) : double.PositiveInfinity;
        row.Height = preferred;
    }
}
