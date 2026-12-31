using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

public static partial class CompositionProperties
{
    public static Clip ApplyValue(ProjectDocument source, Clip clip, CompositionOverride edit)
    {
        if (edit.Address.InstancePath.Length != 0 || edit.Address.Target.ObjectId != clip.Id)
        {
            throw new ArgumentException(nameof(edit));
        }
        return UpdateLayer(source, clip, edit) with { Transform = Transform(clip.Transform, edit) };
    }

    public static Track ApplyValue(Track track, CompositionOverride edit)
    {
        if (edit.Address.InstancePath.Length != 0 || edit.Address.Target.ObjectId != track.Id)
        {
            throw new ArgumentException(nameof(edit));
        }
        return track with
        {
            Transform = Transform(track.Transform, edit),
            Volume = edit.Address.Target.Property == nameof(track.Volume) && edit.Value is { } volume
                ? Math.Max(0, volume.Scalar) : track.Volume
        };
    }

    internal static ProjectDocument Resolve(ProjectDocument source, CompositionOverride[] overrides)
    {
        if (overrides.Length == 0)
        {
            return source;
        }
        var direct = overrides.Where(o => o.Address.InstancePath.Length == 0).ToLookup(o => o.Address.Target.ObjectId);
        var nested = overrides.Where(o => o.Address.InstancePath.Length > 0).ToLookup(o => o.Address.InstancePath[0]);

        EffectInstance Effect(EffectInstance effect)
        {
            foreach (var edit in direct[effect.Id])
            {
                var key = edit.Address.Target.Property;
                if (edit.Value is { Count: 2 } vector)
                {
                    effect = effect with { VectorParameters = new(effect.VectorParameters) { [key] = vector.Vector } };
                }
                else if (edit.Value is { Count: 1 } scalar)
                {
                    effect = effect with { Parameters = new(effect.Parameters) { [key] = scalar.X } };
                }
                else if (edit.Value is { Count: 3 or 4 } extended &&
                    (effect.UsesGraph || effect.ExtendedParameters?.ContainsKey(key) == true))
                {
                    effect = effect with { ExtendedParameters = new(effect.ExtendedParameters ?? []) { [key] = extended } };
                }
                else if (effect.Material is { } material &&
                    !(effect.Role == EffectRole.VisualEffect && Guid.TryParse(key, out _)))
                {
                    if (edit.Value is { } number)
                    {
                        effect = effect with { Material = material with { Values = new(material.Values) { [key] = number.ToFloats() } } };
                    }
                    else if (edit.AssetId is { } texture)
                    {
                        effect = effect with { Material = material with { Textures = new(material.Textures) { [key] = texture } } };
                    }
                }
                else if (edit.AssetId is { } asset)
                {
                    effect = effect.Bind(key, asset);
                }
                effect = effect with { Curves = Curves(effect.Curves, edit), Drivers = Bindings(effect.Drivers, edit) };
            }
            return effect;
        }

        Clip Layer(Clip clip)
        {
            foreach (var edit in direct[clip.Id])
            {
                clip = ApplyValue(source, clip, edit) with
                {
                    Curves = Curves(clip.Curves, edit),
                    Drivers = Bindings(clip.Drivers, edit)
                };
            }
            if (clip.Kind == ClipKind.Composition && nested.Contains(clip.Id))
            {
                // The inner instance is still a definition. Forward the outer edits to its next resolution only.
                var forwarded = nested[clip.Id].Select(edit => edit with
                {
                    Address = edit.Address with { InstancePath = edit.Address.InstancePath[1..] }
                });
                clip = clip with { PropertyOverrides = [.. clip.PropertyOverrides, .. forwarded] };
            }
            return clip with
            {
                Generator = clip.Generator is null ? null : Effect(clip.Generator),
                Effects = clip.Effects.Select(Effect).ToArray()
            };
        }

        Track Apply(Track track)
        {
            foreach (var edit in direct[track.Id])
            {
                track = ApplyValue(track, edit) with
                {
                    Curves = Curves(track.Curves, edit),
                    Drivers = Bindings(track.Drivers, edit)
                };
            }
            return track with
            {
                Effects = track.Effects.Select(Effect).ToArray(),
                Clips = track.Clips.Select(Layer).ToArray(),
                Transitions = track.Transitions.Select(t => t with { Effect = Effect(t.Effect) }).ToArray()
            };
        }

        return source with { Sequence = source.Sequence with { Tracks = source.Sequence.Tracks.Select(Apply).ToArray() } };
    }

    private static AnimationCurve[] Curves(AnimationCurve[] source, CompositionOverride edit)
    {
        if (edit.Keys is not { } keys)
        {
            return source;
        }
        var name = edit.Address.Target.Property;
        var other = source.Where(c => c.Property != name);
        return keys.Length == 0 ? other.ToArray() : [.. other, new(name, [.. keys])];
    }

    private static Dictionary<string, PropertyDriver[]> Bindings(Dictionary<string, PropertyDriver[]> source, CompositionOverride edit)
    {
        if (!edit.HasDrivers && !edit.Offset.HasValue)
        {
            return source;
        }
        var name = edit.Address.Target.Property;
        var result = new Dictionary<string, PropertyDriver[]>(source);
        var drivers = Drivers(source.GetValueOrDefault(name, []), edit);
        if (edit.Offset is { } offset)
        {
            // A relative adjustment follows both the source animation and the ordered driver result.
            drivers = [.. drivers, new(edit.Id, DriverOperation.Add) { Value = offset }];
        }
        if (drivers.Length == 0)
        {
            result.Remove(name);
        }
        else
        {
            result[name] = drivers;
        }
        return result;
    }

    private static ClipTransform Transform(ClipTransform transform, CompositionOverride edit)
    {
        if (edit.Value is not { } value)
        {
            return transform;
        }
        return edit.Address.Target.Property switch
        {
            nameof(transform.BlendMode) => transform with { BlendMode = (BlendMode)(int)value.Scalar },
            nameof(transform.Position) => transform with { Position = value.Vector },
            nameof(transform.Scale) => transform with { Scale = value.Vector },
            nameof(transform.Anchor) => transform with { Anchor = value.Vector },
            nameof(transform.Opacity) => transform with { Opacity = Math.Clamp(value.Scalar, 0, 1) },
            nameof(transform.Rotation) => transform with { Rotation = value.Scalar },
            _ => transform
        };
    }

    private static Clip UpdateLayer(ProjectDocument source, Clip clip, CompositionOverride edit)
    {
        var name = edit.Address.Target.Property;
        if (clip.CompositionId.HasValue && TimelineBlackboard.TryGetId(name, out var input) && edit.HasValue)
        {
            var item = new BlackboardValue { Value = edit.Value, Text = edit.Text, AssetId = edit.AssetId ?? edit.FontAssetId };
            return clip with { BlackboardInputs = new(clip.BlackboardInputs) { [input] = item } };
        }
        if (name == nameof(TextLayer.Content) && clip.Text is { } text && edit.Text is { } content)
        {
            return clip with { Text = TextStyles.Replace(text, content) };
        }
        if (name == nameof(Clip.AssetId) && edit.AssetId is { } id && AssetType(clip) is { } kind)
        {
            if (!source.Assets.Any(a => a.Id == id && a.Kind == kind))
            {
                throw new InvalidDataException(LanguageCatalog.Format("CompositionMissingImage", clip.Name, clip.FieldName ?? name));
            }
            return clip with { AssetId = id };
        }
        if (name == nameof(TextStyle.FontAssetId) && clip.Text is { } title && edit.FontAssetId.HasValue)
        {
            return clip with { Text = TextStyles.SetFont(title, edit.FontAssetId, source.Resources) };
        }
        if (clip.Text is { } layer && typography.TryGetValue(name, out var field))
        {
            var style = TextStyles.Snapshot(TextStyles.Resolve(layer, source.Resources));
            if (edit.Value is { Count: 1 } number)
            {
                var typed = field.PropertyType.IsEnum ? Enum.ToObject(field.PropertyType, (int)number.X)
                    : Convert.ChangeType(number.X, field.PropertyType);
                field.SetValue(style, typed);
            }
            else
            {
                return clip;
            }
            return clip with { Text = TextStyles.Change(layer, style, name == nameof(TextStyle.FaceIndex)
                ? [nameof(TextStyle.FontAssetId), name] : [name]) };
        }
        if (edit.Value is not { } value)
        {
            return clip;
        }
        if (LayerChannels.Properties(clip).Contains(name))
        {
            return LayerChannels.IsVector(name)
                ? LayerChannels.With(clip, name, value.Vector) : LayerChannels.With(clip, name, value.Scalar);
        }
        return name switch
        {
            nameof(LayerBox.Fit) => clip with
            {
                Box = (clip.Box ?? new LayerBox(source.Width, source.Height)) with { Fit = (ImageFit)(int)value.Scalar }
            },
            nameof(Clip.Volume) => clip with { Volume = Math.Max(0, value.Scalar) },
            nameof(Clip.Focus) => clip with { Focus = value.Vector },
            nameof(ShapeLayer.Fill) when clip.Shape is { } shape => clip with { Shape = shape with { Fill = (uint)value.Scalar } },
            nameof(ShapeLayer.Stroke) when clip.Shape is { } shape => clip with { Shape = shape with { Stroke = (uint)value.Scalar } },
            nameof(ShapeLayer.GradientEnd) when clip.Shape is { } shape => clip with { Shape = shape with { GradientEnd = (uint)value.Scalar } },
            nameof(ShapeLayer.Radial) when clip.Shape is { } shape => clip with { Shape = shape with { Radial = value.Scalar != 0 } },
            nameof(ShapeLayer.Closed) when clip.Shape is { } shape => clip with { Shape = shape with { Closed = value.Scalar != 0 } },
            nameof(LayerMask.Inverted) when clip.Mask is { } mask => clip with { Mask = mask with { Inverted = value.Scalar != 0 } },
            _ => clip
        };
    }
}
