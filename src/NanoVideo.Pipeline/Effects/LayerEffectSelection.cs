using NanoVideo.Core.Projects;

namespace NanoVideo.Pipeline;

/// <summary>提取以完整的驱动链为单位。默认保留图层上的手工动画。</summary>
public sealed record LayerEffectSelection(Guid[] Components, Guid[] Effects, string[] Drivers, string[] Curves)
{
    public static LayerEffectSelection From(Clip clip) => new(
        clip.Components.Select(component => component.Id).ToArray(),
        clip.Effects.Where(effect => effect.Stage != ComponentStage.Transition)
            .Select(effect => effect.Id).ToArray(), [.. clip.Drivers.Keys], []);

    public bool Empty => Components.Length == 0 && Effects.Length == 0 && Drivers.Length == 0 && Curves.Length == 0;
}
