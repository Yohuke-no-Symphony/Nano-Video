using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Localization;

namespace NanoVideo.Timeline;

/// <summary>Evaluates properties within one composition instance and frame. Resolves dependencies on demand and preserves the base curves and source project.</summary>
public sealed class PropertyFrame
{
    private readonly Dictionary<Guid, PropertyOwner> owners = [];
    private readonly Dictionary<PropertyReference, PropertyResult> results = [];
    private readonly List<PropertyReference> path = [];
    private readonly HashSet<PropertyReference> active = [];
    private readonly Func<PropertyReference, PropertyValue?>? defaults;
    private readonly Func<DriverSignal, PropertyValue?>? signal;
    private readonly IReadOnlySet<Guid>? inactive;
    private readonly IReadOnlySet<Guid>? reflectedMaterials;

    public PropertyFrame(TimelineSequence sequence, VideoTime time, Func<PropertyReference, PropertyValue?>? defaults = null,
        Func<DriverSignal, PropertyValue?>? signal = null, IReadOnlySet<Guid>? inactive = null,
        IReadOnlySet<Guid>? reflectedMaterials = null)
    {
        if (!double.IsFinite(time))
        {
            throw new ArgumentOutOfRangeException(nameof(time));
        }
        Time = time;
        this.defaults = defaults;
        this.signal = signal;
        this.inactive = inactive;
        this.reflectedMaterials = reflectedMaterials;
        foreach (var track in sequence.Tracks)
        {
            Register(track.Id, new(track, null, null, time));
            foreach (var effect in track.Effects)
            {
                Register(effect.Id, new(track, null, effect, time, effect.Start));
            }
            foreach (var clip in track.Clips)
            {
                Register(clip.Id, new(track, clip, null, time, clip.Start));
                if (clip.Generator is { } generator)
                {
                    Register(generator.Id, new(track, clip, generator, time, clip.Start + generator.Start));
                }
                foreach (var effect in clip.Effects)
                {
                    VideoTime start = effect.Role == EffectRole.Exit
                        ? Math.Max(clip.Start, clip.End - (effect.Duration ?? .5)) : clip.Start + effect.Start;
                    Register(effect.Id, new(track, clip, effect, time, start));
                }
            }
            foreach (var cut in track.Transitions)
            {
                if (!owners.TryGetValue(cut.RightId, out var right))
                {
                    throw new InvalidDataException(LanguageCatalog.Get("SequenceTransitionAdjacency"));
                }
                Register(cut.Effect.Id, new(track, null, cut.Effect, time, right.Start + cut.Effect.Start));
            }
        }
    }

    public VideoTime Time { get; }
    public ILookup<Guid, MaterialParameterWrite>? MaterialWrites { get; init; }

    /// <summary>Copies driver results evaluated for this frame to the preview inspector without sampling unrendered properties.</summary>
    public IReadOnlyDictionary<PropertyReference, PropertyResult> CaptureDriverResults() =>
        results.Where(pair => pair.Value.Steps.Length != 0).ToDictionary().AsReadOnly();

    /// <summary>Checks driver structure and dependency paths without sampling controllers, loading materials or executing scripts.</summary>
    public static void Validate(TimelineSequence sequence)
    {
        var frame = new PropertyFrame(sequence, 0);
        var checkedProperties = new HashSet<PropertyReference>();
        foreach (var (id, owner) in frame.owners)
        {
            if (owner.Drivers is null || owner.Bakes is null)
            {
                throw new InvalidDataException(LanguageCatalog.Format("DriverInvalid", id));
            }
            foreach (var (property, layers) in owner.Bakes)
            {
                var address = new PropertyReference(id, property);
                if (string.IsNullOrWhiteSpace(property) || layers is not { Length: > 0 })
                {
                    throw frame.Invalid(address);
                }
                var previous = double.NegativeInfinity;
                var count = owner.Manual(property)?.Count;
                foreach (var layer in layers)
                {
                    if (layer is not { IsValid: true } || layer.Range.In < previous ||
                        count.HasValue && count != layer.Channels.Length)
                    {
                        throw frame.Invalid(address);
                    }
                    count = layer.Channels.Length;
                    previous = layer.Range.Out;
                }
            }
            var ids = new HashSet<Guid>();
            foreach (var (property, drivers) in owner.Drivers)
            {
                var address = new PropertyReference(id, property);
                if (drivers is null || drivers.Any(d => d is null || !ids.Add(d.Id)))
                {
                    throw frame.Invalid(address);
                }
                frame.Visit(address, null, checkedProperties);
            }
        }
    }

    public PropertyValue Read(Guid objectId, string property, PropertyValue? fallback = null) =>
        Evaluate(new(objectId, property), fallback).Value;

    public PropertyResult Evaluate(PropertyReference property, PropertyValue? fallback = null)
    {
        if (!results.TryGetValue(property, out var result))
        {
            Visit(property, fallback, null);
            result = results[property];
        }
        return result;
    }

    public bool TryRead(Guid objectId, string property, out PropertyValue value, out string? error,
        PropertyValue? fallback = null)
    {
        var success = TryEvaluate(new(objectId, property), out var result, out error, fallback);
        value = result.Value;
        return success;
    }

    /// <summary>Allows manual edits while dependencies are unavailable. Errors stay local to the affected property.</summary>
    public bool TryEvaluate(PropertyReference property, out PropertyResult result, out string? error,
        PropertyValue? fallback = null)
    {
        try
        {
            result = Evaluate(property, fallback);
            error = null;
            return true;
        }
        catch (InvalidDataException ex)
        {
            error = ex.Message;
            var value = fallback is { IsValid: true } valid ? valid : new PropertyValue(0);
            if (owners.TryGetValue(property.ObjectId, out var owner))
            {
                try
                {
                    value = Manual(owner, property, fallback, MaterialDefault(property));
                }
                catch (InvalidDataException)
                {
                    // If neither a source object nor a default exists, let the caller supply an editable initial value.
                }
            }
            result = new(value, value, []);
            return false;
        }
    }

    public ClipTransform Transform(Guid objectId) => Transform(objectId, false, out _);

    public bool TryTransform(Guid objectId, out ClipTransform value, out string? error)
    {
        try
        {
            value = Transform(objectId, true, out error);
            return error is null;
        }
        catch (InvalidDataException ex)
        {
            error = ex.Message;
            value = new();
            return false;
        }
    }

    private ClipTransform Transform(Guid objectId, bool recover, out string? error)
    {
        if (!owners.TryGetValue(objectId, out var owner) || !owner.HasTransform)
        {
            throw new InvalidDataException(LanguageCatalog.Format("DriverMissing", objectId));
        }
        var transform = owner.Transform;
        error = null;
        if (owner.Drivers.Count == 0 && owner.Bakes.Count == 0)
        {
            return transform;
        }
        string? issue = null;
        PropertyValue Get(string name, PropertyValue manual)
        {
            if (!owner.Drivers.ContainsKey(name) && !owner.Bakes.ContainsKey(name))
            {
                return manual;
            }
            if (!recover)
            {
                return Read(objectId, name);
            }
            if (!TryRead(objectId, name, out var value, out var reason, manual))
            {
                issue ??= reason;
            }
            return value;
        }

        var result = transform with
        {
            Position = Get(nameof(ClipTransform.Position), transform.Position).Vector,
            Anchor = Get(nameof(ClipTransform.Anchor), transform.Anchor).Vector,
            Scale = Get(nameof(ClipTransform.Scale), transform.Scale).Vector,
            Rotation = Get(nameof(ClipTransform.Rotation), transform.Rotation).Scalar,
            Opacity = Get(nameof(ClipTransform.Opacity), transform.Opacity).Scalar
        };
        error = issue;
        return result;
    }

    private void Register(Guid id, PropertyOwner owner)
    {
        if (id == Guid.Empty || !owners.TryAdd(id, owner))
        {
            throw new InvalidDataException(LanguageCatalog.Format("DriverInvalid", id));
        }
    }

    // Traverse long reference chains with an explicit stack. Track same-frame callback reads on the active path to prevent indirect recursion.
    private void Visit(PropertyReference root, PropertyValue? fallback, HashSet<PropertyReference>? checkedProperties)
    {
        var initialDepth = path.Count;
        var pending = new Stack<(PropertyReference Address, bool Finish)>();
        pending.Push((root, false));
        try
        {
            while (pending.TryPop(out var item))
            {
                var address = item.Address;
                if (checkedProperties?.Contains(address) ?? results.ContainsKey(address))
                {
                    continue;
                }
                if (!owners.TryGetValue(address.ObjectId, out var owner))
                {
                    throw Missing(address);
                }
                if (string.IsNullOrWhiteSpace(address.Property) || owner.Drivers is null || owner.Bakes is null)
                {
                    throw Invalid(address);
                }
                var drivers = owner.Drivers.GetValueOrDefault(address.Property, []);
                if (item.Finish)
                {
                    if (checkedProperties is null)
                    {
                        results[address] = Compute(address, owner, drivers, address == root ? fallback : null);
                    }
                    else
                    {
                        checkedProperties.Add(address);
                    }
                    active.Remove(address);
                    path.RemoveAt(path.Count - 1);
                    continue;
                }
                if (!active.Add(address))
                {
                    var chain = string.Join(" → ", path.Append(address).Select(Label));
                    throw new InvalidDataException(LanguageCatalog.Format("DriverCycle", chain));
                }
                path.Add(address);
                pending.Push((address, true));
                if (drivers is null)
                {
                    throw Invalid(address);
                }
                // Use frozen values within the converted interval. Other properties can still read this one. Validate dependencies outside the interval as well.
                if (checkedProperties is null && owner.BakeAt(address.Property, MaterialDefault(address)?.Count) != null)
                {
                    continue;
                }
                for (var i = drivers.Length - 1; i >= 0; i--)
                {
                    var driver = drivers[i];
                    if (driver is null || !DriverMath.IsValid(driver))
                    {
                        throw Invalid(address);
                    }
                    if (driver.Enabled && driver.Operation != DriverOperation.Clamp && driver.Source is { } source &&
                        (checkedProperties is not null || !Bypassed(driver, owner.LocalTime)))
                    {
                        pending.Push((source, false));
                    }
                }
            }
        }
        finally
        {
            while (path.Count > initialDepth)
            {
                active.Remove(path[^1]);
                path.RemoveAt(path.Count - 1);
            }
        }
    }

    private PropertyResult Compute(PropertyReference address, PropertyOwner owner, PropertyDriver[] drivers,
        PropertyValue? fallback)
    {
        var material = MaterialDefault(address);
        var baked = owner.BakeAt(address.Property, material?.Count)?.Evaluate(owner.LocalTime);
        var manual = Manual(owner, address, fallback ?? baked, material);
        var value = baked ?? manual;
        if (!value.IsValid || value.Count != manual.Count)
        {
            throw Invalid(address);
        }
        var steps = new DriverStep[drivers.Length];
        for (var i = 0; i < drivers.Length; i++)
        {
            var driver = drivers[i];
            if (baked.HasValue || !driver.Enabled || Bypassed(driver, owner.LocalTime) ||
                driver.ControllerId is { } instance && inactive?.Contains(instance) == true)
            {
                steps[i] = new(driver, null, value, false);
                continue;
            }
            try
            {
                PropertyValue? input = null;
                if (driver.Operation != DriverOperation.Clamp)
                {
                    var raw = driver.Source is { } source ? results[source].Value :
                        driver.ControllerId is { } controller
                            ? signal?.Invoke(new(address, driver, Time, owner.LocalTime)) ??
                                throw new InvalidDataException(LanguageCatalog.Format("DriverMissing", $"{controller}.{driver.Output}"))
                            : driver.Value;
                    input = DriverMath.Map(driver, raw);
                }
                value = DriverMath.Apply(driver, value, input);
                if (!value.IsValid)
                {
                    throw Invalid(address);
                }
                steps[i] = new(driver, input, value, true);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or ArithmeticException)
            {
                throw Invalid(address, ex);
            }
        }
        if (owner.HasTransform && address.Property == nameof(ClipTransform.Opacity))
        {
            value = Math.Clamp(value.Scalar, 0, 1);
        }
        return new(manual, value, steps);
    }

    // For reflected materials, use channel counts from current declarations. Uncompiled projects still use saved manual values.
    private PropertyValue? MaterialDefault(PropertyReference property) =>
        reflectedMaterials?.Contains(property.ObjectId) == true ? defaults?.Invoke(property) ?? throw Missing(property) : null;

    private PropertyValue Manual(PropertyOwner owner, PropertyReference property, PropertyValue? fallback, PropertyValue? material)
    {
        try
        {
            var compatible = material is null || fallback?.Count == material.Value.Count ? fallback : null;
            var value = owner.Manual(property.Property, material?.Count) ?? compatible ?? material ??
                defaults?.Invoke(property) ?? throw Missing(property);
            return value.IsValid ? value : throw Invalid(property);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or ArithmeticException)
        {
            throw Invalid(property, ex);
        }
    }

    private static bool Bypassed(PropertyDriver driver, VideoTime time) => driver.Bypass.Any(range => range.Contains(time));

    private string Label(PropertyReference property) => owners.TryGetValue(property.ObjectId, out var owner)
        ? $"{owner.Name} ({property.ObjectId}).{property.Property}" : $"{property.ObjectId}.{property.Property}";

    private InvalidDataException Invalid(PropertyReference property, Exception? inner = null) =>
        new(LanguageCatalog.Format("DriverInvalid", Label(property)), inner);

    private InvalidDataException Missing(PropertyReference property) =>
        new(LanguageCatalog.Format("DriverMissing", Label(property)));
}
