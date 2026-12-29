using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline;

public static class PropertyBindings
{
    public static PropertyValue MapInput(PropertyDriver driver, PropertyValue input)
    {
        if (!DriverMath.IsValid(driver) || !input.IsValid)
        {
            throw new InvalidDataException(NanoVideo.Localization.LanguageCatalog.Format("DriverInvalid", driver.Id));
        }
        return DriverMath.Map(driver, input);
    }

    public static bool HasDrivers(TimelineSequence sequence) => sequence.Tracks.Any(track =>
        track.Drivers is not { Count: 0 } || track.Bakes is not { Count: 0 } ||
        track.Effects.Any(Has) || track.Transitions.Any(t => Has(t.Effect)) ||
        track.Clips.Any(clip => clip.Drivers is not { Count: 0 } || clip.Bakes is not { Count: 0 } ||
            clip.Generator is { } generator && Has(generator) || clip.Effects.Any(Has)));

    private static bool Has(EffectInstance effect) =>
        effect.Drivers is not { Count: 0 } || effect.Bakes is not { Count: 0 };

    public static TimelineSequence Set(TimelineSequence sequence, PropertyReference address, PropertyDriver[] drivers)
    {
        var found = false;
        Dictionary<string, PropertyDriver[]> Replace(Dictionary<string, PropertyDriver[]> previous)
        {
            found = true;
            var edited = new Dictionary<string, PropertyDriver[]>(previous);
            if (drivers.Length == 0)
            {
                edited.Remove(address.Property);
            }
            else
            {
                edited[address.Property] = drivers;
            }
            return edited;
        }

        EffectInstance Effect(EffectInstance effect) => effect.Id == address.ObjectId
            ? effect with { Drivers = Replace(effect.Drivers) } : effect;

        var next = ClipBindings.MapOwners(sequence, Effect,
            clip => clip.Id == address.ObjectId ? clip with { Drivers = Replace(clip.Drivers) } : clip,
            track => track.Id == address.ObjectId ? track with { Drivers = Replace(track.Drivers) } : track);
        if (!found)
        {
            throw new InvalidDataException(NanoVideo.Localization.LanguageCatalog.Format("DriverMissing", address));
        }
        PropertyFrame.Validate(next);
        return next;
    }
}
