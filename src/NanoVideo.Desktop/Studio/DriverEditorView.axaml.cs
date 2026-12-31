using Avalonia.Controls;
using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class DriverEditorView : UserControl
{
    internal DriverEditorView(DriverEditorViewModel model, PropertyDriver original, int count)
    {
        InitializeComponent();
        DataContext = model;
        var mapping = original.Mapping ?? new();
        DriverAmount.Configure("DriverAmount", count, original.Value);
        DriverWeight.Configure("DriverWeight", 1, original.Weight);
        DriverLow.Configure("DriverLow", count, original.Minimum);
        DriverHigh.Configure("DriverHigh", count, original.Maximum);
        DriverInput.Configure("DriverInput", 2, new(mapping.InputMin, mapping.InputMax), range: true);
        OutputLow.Configure("DriverLow", count, mapping.OutputMin);
        OutputHigh.Configure("DriverHigh", count, mapping.OutputMax);
        DriverAttack.Configure("DriverAttack", 1, mapping.Attack * 1000);
        DriverRelease.Configure("DriverRelease", 1, mapping.Release * 1000);
        model.PropertyChanged += (_, _) => Error.IsVisible = false;
    }
}
