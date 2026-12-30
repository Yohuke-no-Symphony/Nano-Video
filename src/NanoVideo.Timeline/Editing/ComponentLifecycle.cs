using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Timeline;

/// <summary>Structural constraints shared by all timeline entry points. Checks only changed slots and opens older projects without loading scripts or allocating render resources.</summary>
public static class ComponentLifecycle
{
    public static EffectInstance OnAttach(Clip clip, EffectInstance component)
    {
        if (!Enum.IsDefined(component.Role) || !ComponentCatalog.Get(component.Role).CanAttach(clip))
        {
            throw Conflict();
        }
        if (component.Role is EffectRole.Entrance or EffectRole.Exit)
        {
            component = component with { Start = 0, Duration = Math.Min(component.Duration ?? .5, clip.Duration) };
        }
        return component;
    }

    public static void OnValidate(TimelineSequence sequence, Clip? clip, EffectInstance[] before, EffectInstance[] after,
        TimelineSequence? afterEdit = null)
    {
        if (before == after)
        {
            return;
        }
        var ids = new HashSet<Guid>();
        var unique = new HashSet<EffectRole>();
        foreach (var effect in after)
        {
            if (!Enum.IsDefined(effect.Role) || effect.Id == Guid.Empty || !ids.Add(effect.Id))
            {
                throw Conflict();
            }
            var descriptor = ComponentCatalog.Get(effect.Role);
            if (descriptor.DisallowMultiple && !unique.Add(effect.Role))
            {
                throw Conflict();
            }
            var previous = Array.Find(before, item => item.Id == effect.Id);
            if (previous == effect)
            {
                continue;
            }
            if (previous is null && IsUsed(sequence, effect.Id) ||
                previous is not null && previous.Role != effect.Role ||
                effect.MissingDependency && effect.Enabled ||
                clip is not null && !effect.MissingDependency && !descriptor.Compatible(clip.Kind) ||
                clip is null && effect.Role is not (EffectRole.Graph or EffectRole.MaterialEffect) ||
                descriptor.Graph is null && effect.GraphId != Guid.Empty ||
                effect.Material is not null && (effect.Role is not (EffectRole.Graph or EffectRole.ContentMaterial or
                    EffectRole.MaterialEffect or EffectRole.VisualEffect) || effect.Role == EffectRole.Graph && effect.GraphId != Guid.Empty) ||
                effect.Local && !descriptor.CanChangeSpace)
            {
                throw Conflict();
            }
            if (effect.Start < 0 || effect.Duration is <= 0 || effect.SimulationOffset < 0 ||
                !double.IsFinite(effect.Start + (effect.Duration ?? 0) + effect.SimulationOffset) ||
                effect.Stage == ComponentStage.Transition && (effect.Start != 0 || effect.Duration is null) ||
                clip is not null && (effect.Start >= clip.Duration || effect.Start + effect.Duration > clip.Duration + 1e-7))
            {
                throw new InvalidOperationException(LanguageCatalog.Get("SequenceEffectOutsideClip"));
            }
        }
        if (before.Any(item => !ids.Contains(item.Id)))
        {
            foreach (var effect in before.Where(item => !ids.Contains(item.Id)))
            {
                // Extraction can move a component and its driver in one edit. Only references left behind can block removal.
                OnDetach(afterEdit ?? sequence, effect.Id);
            }
        }
    }

    public static void OnDetach(TimelineSequence sequence, Guid id) => ComponentEdits.EnsureUnused(sequence, id);

    internal static bool IsUsed(TimelineSequence sequence, Guid id) =>
        sequence.Controllers.Any(c => c.Id == id) || sequence.Tracks.Any(t => t.Id == id ||
            t.Components.Any(c => c.Id == id) || t.Clips.Any(c => c.Id == id || c.Components.Any(s => s.Id == id)) ||
            TimelineProperties.Instances(t).Any(effect => effect.Id == id));

    private static InvalidOperationException Conflict() => new(LanguageCatalog.Get("ComponentConflict"));
}
