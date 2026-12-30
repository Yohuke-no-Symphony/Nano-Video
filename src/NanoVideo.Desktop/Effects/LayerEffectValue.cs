using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Effects;

internal sealed partial class LayerEffectValue(VisualNode input, PropertyValue value,
    Action<LayerEffectValue> changed) : ObservableObject
{
    [ObservableProperty]
    private decimal x = (decimal)value.X;

    [ObservableProperty]
    private decimal y = (decimal)value.Y;

    [ObservableProperty]
    private decimal z = (decimal)value.Z;

    [ObservableProperty]
    private decimal w = (decimal)value.W;

    public Guid Id => input.Id;
    public bool ReadOnly { get; init; }
    public string Title => input.Label;
    public bool IsVector => value.Count >= 2;
    public bool HasZ => value.Count >= 3;
    public bool HasW => value.Count == 4;
    public PropertyValue Value => new((double)X, (double)Y, (double)Z, (double)W, value.Count);

    partial void OnXChanged(decimal value) => changed(this);
    partial void OnYChanged(decimal value) => changed(this);
    partial void OnZChanged(decimal value) => changed(this);
    partial void OnWChanged(decimal value) => changed(this);
}
