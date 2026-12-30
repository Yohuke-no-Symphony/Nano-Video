using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

/// <summary>Edits public composition interfaces and local overrides on precomposition clips. Merges them only when creating an instance snapshot.</summary>
public static partial class CompositionProperties
{
    public static IEnumerable<CompositionParameter> Published(TimelineSequence sequence)
    {
        foreach (var parameter in sequence.Parameters)
        {
            yield return parameter;
        }
        foreach (var field in sequence.Tracks.SelectMany(t => t.Clips).Where(c =>
            !string.IsNullOrWhiteSpace(c.FieldName) && c.Kind is ClipKind.Image or ClipKind.Text))
        {
            var address = new CompositionAddress(new(field.Id, field.Kind == ClipKind.Text ? nameof(TextLayer.Content) : nameof(Clip.AssetId)));
            if (!sequence.Parameters.Any(p => p.Address == address))
            {
                yield return new(field.Id, field.FieldName!, address);
            }
        }
    }

    public static TimelineSequence Expose(TimelineSequence sequence, CompositionAddress address, string? name)
    {
        var existing = sequence.Parameters.FirstOrDefault(p => p.Address == address);
        if (existing is null && address.InstancePath.Length == 0 &&
            sequence.Tracks.SelectMany(t => t.Clips).FirstOrDefault(c => c.Id == address.Target.ObjectId) is { } layer &&
            (layer.Kind == ClipKind.Text && address.Target.Property == nameof(TextLayer.Content) ||
             layer.Kind == ClipKind.Image && address.Target.Property == nameof(Clip.AssetId)))
        {
            var title = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
            return sequence with
            {
                Tracks = sequence.Tracks.Select(track => track with
                {
                    Clips = track.Clips.Select(clip => clip.Id == layer.Id ? clip with { FieldName = title } : clip).ToArray()
                }).ToArray()
            };
        }
        if (string.IsNullOrWhiteSpace(name))
        {
            return existing is null ? sequence : sequence with
            {
                Parameters = sequence.Parameters.Where(p => p.Address != address).ToArray()
            };
        }
        var label = name.Trim();
        return sequence with
        {
            Parameters = existing is null ? [.. sequence.Parameters, new(Guid.NewGuid(), label, address)]
                : sequence.Parameters.Select(p => p == existing ? p with { Name = label } : p).ToArray()
        };
    }

    public static IEnumerable<CompositionAddress> LocalAddresses(Clip clip) =>
        clip.PropertyOverrides.Select(p => p.Address)
            .Concat(clip.TextOverrides.Keys.Select(id => new CompositionAddress(new(id, nameof(TextLayer.Content)))))
            .Concat(clip.ImageOverrides.Keys.Select(id => new CompositionAddress(new(id, nameof(Clip.AssetId)))))
            .Distinct();

    public static CompositionOverride? Local(Clip clip, CompositionAddress address)
    {
        var local = clip.PropertyOverrides.FirstOrDefault(p => p.Address == address);
        if (local is not null || address.InstancePath.Length > 0)
        {
            return local;
        }
        var target = address.Target;
        return target.Property switch
        {
            nameof(TextLayer.Content) when clip.TextOverrides.TryGetValue(target.ObjectId, out var text) => new(address) { Text = text },
            nameof(Clip.AssetId) when clip.ImageOverrides.TryGetValue(target.ObjectId, out var image) => new(address) { AssetId = image },
            _ => null
        };
    }

    public static Clip Change(Clip clip, CompositionAddress address, Func<CompositionOverride, CompositionOverride> edit,
        bool legacy = false)
    {
        var local = Local(clip, address);
        var next = edit(local ?? new(address));
        if (clip.Kind != ClipKind.Composition || next.Address != address || next.FontAssetId == Guid.Empty ||
            address.Target.Property == nameof(TextStyle.Family) && next.Text is not null ||
            next.Value is { IsValid: false } || next.Offset is { IsValid: false })
        {
            throw new ArgumentException(nameof(CompositionOverride));
        }
        var id = address.Target.ObjectId;
        var content = address.Target.Property == nameof(TextLayer.Content);
        if (address.InstancePath.Length == 0 && (content || address.Target.Property == nameof(Clip.AssetId)) &&
            (legacy || (content ? clip.TextOverrides.ContainsKey(id) : clip.ImageOverrides.ContainsKey(id))))
        {
            if (content)
            {
                var text = new Dictionary<Guid, string>(clip.TextOverrides);
                text.Remove(id);
                if (legacy && next.Text is not null)
                {
                    text[id] = next.Text;
                }
                clip = clip with { TextOverrides = text };
            }
            else
            {
                var images = new Dictionary<Guid, Guid>(clip.ImageOverrides);
                images.Remove(id);
                if (legacy && next.AssetId.HasValue)
                {
                    images[id] = next.AssetId.Value;
                }
                clip = clip with { ImageOverrides = images };
            }
            if (legacy)
            {
                return clip with { PropertyOverrides = clip.PropertyOverrides.Where(p => p.Address != address).ToArray() };
            }
            // Local in the legacy dictionary is a temporary view. Convert an internal field's address on first edit and preserve other stale fields with the same ID.
            local = clip.PropertyOverrides.FirstOrDefault(p => p.Address == address);
        }
        if (next.Keys is { } keys && (keys.Any(k => !k.IsValid || k.Time < 0 || k.Channels != keys[0].Channels) ||
            keys.Zip(keys.Skip(1)).Any(pair => pair.First.Time >= pair.Second.Time)))
        {
            throw new InvalidDataException(LanguageCatalog.Get("SequenceInvalidKeyframe"));
        }
        if (address.Target.Property == nameof(TextStyle.FontAssetId) &&
            (next.FontAssetId is null || next.FontAssetId != local?.FontAssetId) ||
            address.Target.Property == nameof(TextStyle.FaceIndex) && next.Empty && local is not null)
        {
            var paired = address.Target.Property == nameof(TextStyle.FontAssetId)
                ? nameof(TextStyle.FaceIndex) : nameof(TextStyle.FontAssetId);
            var other = address with { Target = address.Target with { Property = paired } };
            if (clip.PropertyOverrides.Any(p => p.Address == other))
            {
                clip = clip with { PropertyOverrides = clip.PropertyOverrides.Where(p => p.Address != other).ToArray() };
            }
        }
        if (next == local)
        {
            return clip;
        }
        if (next.Empty)
        {
            return local is null ? clip : clip with
            {
                PropertyOverrides = clip.PropertyOverrides.Where(p => p != local).ToArray()
            };
        }
        return clip with
        {
            PropertyOverrides = local is null ? [.. clip.PropertyOverrides, next]
                : clip.PropertyOverrides.Select(p => p == local ? next : p).ToArray()
        };
    }

    public static PropertyDriver[] Drivers(PropertyDriver[] source, CompositionOverride edit)
    {
        if (edit.Drivers is not null)
        {
            return edit.Drivers;
        }
        if (!edit.HasDrivers)
        {
            return source;
        }
        var changed = edit.EditedDrivers.ToDictionary(d => d.Id);
        return source.Where(d => !edit.RemovedDrivers.Contains(d.Id))
            .Select(d => changed.GetValueOrDefault(d.Id, d)).Concat(edit.LocalDrivers).ToArray();
    }

    public static bool RequiresLocalOrder(PropertyDriver[] source, PropertyDriver[] updated)
    {
        var ids = updated.Select(d => d.Id).ToHashSet();
        var inherited = source.Where(d => ids.Contains(d.Id)).Select(d => d.Id).ToArray();
        return !inherited.SequenceEqual(updated.Take(inherited.Length).Select(d => d.Id));
    }

    /// <summary>Preserves source order when editing inherited items or appending local ones. Reordering inherited items requires explicitly choosing a local list.</summary>
    public static CompositionOverride ChangeDrivers(CompositionOverride edit, PropertyDriver[] source,
        PropertyDriver[] updated, bool localOrder = false)
    {
        var result = edit.InheritDrivers();
        if (edit.Drivers is not null || localOrder)
        {
            return result with { Drivers = [.. updated] };
        }
        if (RequiresLocalOrder(source, updated))
        {
            throw new InvalidOperationException(LanguageCatalog.Get("CompositionDriverOrder"));
        }
        var inherited = source.ToDictionary(d => d.Id);
        var present = updated.Select(d => d.Id).ToHashSet();
        return result with
        {
            EditedDrivers = updated.Where(d => inherited.TryGetValue(d.Id, out var original) && original != d).ToArray(),
            RemovedDrivers = source.Where(d => !present.Contains(d.Id)).Select(d => d.Id).ToArray(),
            LocalDrivers = updated.Where(d => !inherited.ContainsKey(d.Id)).ToArray()
        };
    }
}
