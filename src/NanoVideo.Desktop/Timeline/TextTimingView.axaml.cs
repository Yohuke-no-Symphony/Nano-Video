using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class TextTimingView : UserControl
{
    private bool selecting;

    public TextTimingView()
    {
        InitializeComponent();
        SizeChanged += (_, e) =>
        {
            var wide = e.NewSize.Width >= 575;
            Grid.SetRow(Detail, wide ? 0 : 1);
            Grid.SetColumn(Detail, wide ? 1 : 0);
            Detail.Width = wide ? 254 : double.NaN;
            CueLane.Height = wide ? 154 : 94;
        };
        CueContent.PropertyChanged += (_, e) =>
        {
            if (!selecting && CueContent.IsFocused && DataContext is TextTimingViewModel model &&
                (e.Property == TextBox.SelectionStartProperty || e.Property == TextBox.SelectionEndProperty))
            {
                model.Select(CueContent.SelectionStart, CueContent.SelectionEnd);
            }
        };
    }

    public void ShowRange(int start, int end)
    {
        selecting = true;
        CueContent.SelectionStart = start;
        CueContent.SelectionEnd = end;
        selecting = false;
    }

    private void Expand(object? sender, RoutedEventArgs e)
    {
        if (DataContext is TextTimingViewModel model && TopLevel.GetTopLevel(this) is Window owner)
        {
            new TextTimingEditorWindow(model).Show(owner);
        }
    }
}
