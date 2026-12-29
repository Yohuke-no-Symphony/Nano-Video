using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Effects;

internal sealed partial class LayerEffectStep(string title, bool selected, Action changed) : ObservableObject
{
    [ObservableProperty]
    private bool included = selected;

    public string Title => title;
    public bool CanMove { get; init; }
    public Guid? ComponentId { get; init; }
    public EffectInstance? Effect { get; init; }
    public string? Driver { get; init; }
    public string? Curve { get; init; }

    partial void OnIncludedChanged(bool value) => changed();
}
