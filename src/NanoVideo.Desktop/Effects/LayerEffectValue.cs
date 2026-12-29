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

    public Guid Id => input.Id;
    public bool ReadOnly { get; init; }
    public string Title => input.Label;
    public bool IsVector => value.Count == 2;
    public PropertyValue Value => IsVector ? new(new Vector2((double)X, (double)Y)) : new((double)X);

    partial void OnXChanged(decimal value) => changed(this);
    partial void OnYChanged(decimal value) => changed(this);
}
