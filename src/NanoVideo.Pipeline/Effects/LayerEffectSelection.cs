using NanoVideo.Core.Projects;

namespace NanoVideo.Pipeline;

/// <summary>Extracts whole driver chains. Manual animation stays on the layer by default.</summary>
public sealed record LayerEffectSelection(Guid[] Components, Guid[] Effects, string[] Drivers, string[] Curves)
{
    public static LayerEffectSelection From(Clip clip) => new(
        clip.Components.Select(component => component.Id).ToArray(),
        clip.Effects.Where(effect => effect.Stage != ComponentStage.Transition)
            .Select(effect => effect.Id).ToArray(), [.. clip.Drivers.Keys], []);

    public bool Empty => Components.Length == 0 && Effects.Length == 0 && Drivers.Length == 0 && Curves.Length == 0;
}
