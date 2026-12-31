namespace NanoVideo.Core.Projects;

public sealed class RigBinding
{
    private readonly Dictionary<Guid, RigBone> bones;
    private readonly RigBone[] ordered;
    private readonly Dictionary<string, PropertyValue> defaults;

    public RigBinding(RigAsset asset)
    {
        Asset = asset;
        Validate();
        bones = asset.Bones.ToDictionary(b => b.Id);
        ordered = TopologicalOrder();
        defaults = RigChannels.Defaults(asset);
        Bind = new(Forward(defaults), defaults, []);
    }

    public RigAsset Asset { get; }
    public RigFrame Bind { get; }

    public static InvalidDataException Invalid(object item) =>
        new(NanoVideo.Localization.LanguageCatalog.Format("Rig.Invalid", item));

    private void Validate()
    {
        var asset = Asset;
        if (asset is not { Width: > 0, Height: > 0, Bones: { Length: > 0 }, Constraints: not null, Slots: not null } ||
            asset.Id == Guid.Empty)
        {
            throw Invalid(nameof(RigAsset));
        }
        HashSet<Guid> ids = [Guid.Empty];
        foreach (var bone in asset.Bones)
        {
            if (bone is null || !ids.Add(bone.Id) || string.IsNullOrWhiteSpace(bone.Name) ||
                !bone.Position.IsFinite || !double.IsFinite(bone.Length) || bone.Length <= 0 ||
                !double.IsFinite(bone.Rotation) || !double.IsFinite(bone.MinRotation) || !double.IsFinite(bone.MaxRotation) ||
                bone.MinRotation > 0 || bone.MaxRotation < 0)
            {
                throw Invalid(bone?.Name ?? nameof(RigBone));
            }
        }
        var known = asset.Bones.ToDictionary(b => b.Id);
        foreach (var ik in asset.Constraints)
        {
            if (ik is null || !ids.Add(ik.Id) || !ik.Target.IsFinite || !double.IsFinite(ik.Weight) ||
                ik.Weight is < 0 or > 1 || ik.Bend is not (-1 or 1) ||
                !known.TryGetValue(ik.BoneId, out var bone) || !bone.ParentId.HasValue || bone.Position == default)
            {
                throw Invalid(ik?.Name ?? nameof(RigIk));
            }
        }
        foreach (var slot in asset.Slots)
        {
            if (slot is null || !ids.Add(slot.Id) || slot.ImageId == Guid.Empty ||
                slot.Alternatives is null || slot.Alternatives.Contains(Guid.Empty) ||
                slot.Mesh is not { Vertices: { Length: >= 3 }, Indices: { Length: >= 3 } } mesh ||
                mesh.Indices.Length % 3 != 0)
            {
                throw Invalid(slot?.Name ?? nameof(RigSlot));
            }
            for (var i = 0; i < mesh.Vertices.Length; i++)
            {
                var v = mesh.Vertices[i];
                if (v is null || !v.Position.IsFinite || !v.UV.IsFinite || v.Opacity is not (>= 0 and <= 1) ||
                    v.Weights is not { Length: > 0 } weights ||
                    weights.Any(w => !known.ContainsKey(w.BoneId) || !double.IsFinite(w.Weight) || w.Weight is < 0 or > 1) ||
                    weights.DistinctBy(w => w.BoneId).Count() != weights.Length ||
                    Math.Abs(weights.Sum(w => w.Weight) - 1) > 1e-6)
                {
                    throw Invalid($"{slot.Name} · {nameof(RigVertex)} {i}");
                }
            }
            for (var i = 0; i < mesh.Indices.Length; i += 3)
            {
                Vector2 At(int corner)
                {
                    var index = mesh.Indices[i + corner];
                    return (uint)index < mesh.Vertices.Length ? mesh.Vertices[index].Position :
                        throw Invalid($"{slot.Name} · {nameof(RigMesh)} {i / 3}");
                }
                var a = At(1) - At(0);
                var b = At(2) - At(0);
                if (Math.Abs(a.X * b.Y - a.Y * b.X) < 1e-10)
                {
                    throw Invalid($"{slot.Name} · {nameof(RigMesh)} {i / 3}");
                }
            }
        }
    }

    private RigBone[] TopologicalOrder()
    {
        var children = Asset.Bones.Where(b => b.ParentId.HasValue).ToLookup(b => b.ParentId!.Value);
        var queue = new Queue<RigBone>(Asset.Bones.Where(b => !b.ParentId.HasValue));
        List<RigBone> sorted = [];
        while (queue.TryDequeue(out var bone))
        {
            sorted.Add(bone);
            foreach (var child in children[bone.Id])
            {
                queue.Enqueue(child);
            }
        }
        if (sorted.Count != bones.Count)
        {
            throw Invalid(Asset.Bones.Except(sorted).First().Name);
        }
        return [.. sorted];
    }

    public RigFrame Evaluate(RigInstance instance, VideoTime sourceTime, RigPose? pose = null, RigAnimation? animation = null)
        => Evaluate(instance, sourceTime, pose, animation, null);

    internal RigFrame Evaluate(RigInstance instance, VideoTime sourceTime, RigPose? pose, RigAnimation? animation,
        RigLayerEvaluator? mixer)
    {
        if (instance.RigId != Asset.Id || instance.Overrides is null || instance.Mapping is null ||
            instance.PoseId != pose?.Id || instance.AnimationId != (animation?.Id ?? mixer?.Mixer.Animator.Id) || !double.IsFinite(sourceTime))
        {
            throw Invalid(instance.RigId);
        }
        var values = new Dictionary<string, PropertyValue>(defaults);
        void Set(string property, PropertyValue value, Guid source)
        {
            if (!RigChannels.IsChannel(property) || !value.IsValid)
            {
                throw Invalid(property);
            }
            var name = source == Asset.Id ? property : RigChannels.Map(property, instance.Mapping);
            if (!defaults.TryGetValue(name, out var expected) || expected.Count != value.Count)
            {
                throw Invalid(name);
            }
            values[name] = value;
        }
        if (pose is not null)
        {
            foreach (var (name, value) in pose.Values ?? throw Invalid(pose.Id))
            {
                Set(name, value, pose.RigId);
            }
        }
        if (animation is not null)
        {
            if (!double.IsFinite(animation.Duration) || animation.Duration < 0 || animation.Curves is null)
            {
                throw Invalid(animation.Id);
            }
            var time = Math.Clamp(sourceTime, 0, animation.Duration);
            if (instance.Loop && animation.Duration > 0)
            {
                time = sourceTime % animation.Duration;
                if (time < 0)
                {
                    time += animation.Duration;
                }
            }
            foreach (var curve in animation.Curves)
            {
                if (curve?.Keys is not { Length: > 0 } ||
                    animation.Duration == 0 && (curve.Keys.Length != 1 || curve.Keys[0] is null || curve.Keys[0].Time != 0))
                {
                    throw Invalid(animation.Id);
                }
                Set(curve.Property, curve.EvaluateValue(time), animation.RigId);
            }
        }
        var layers = mixer?.Apply(instance, sourceTime, values, defaults);
        foreach (var (key, value) in instance.Overrides)
        {
            Set(key, value, Asset.Id);
        }
        var joints = Forward(values);
        Dictionary<string, PropertyValue>? solved = null;
        List<Guid> unreachable = [];
        foreach (var ik in Asset.Constraints)
        {
            var weight = Math.Clamp(values[RigChannels.Weight(ik.Id)].Scalar, 0, 1);
            if (weight == 0)
            {
                continue;
            }
            var target = values[RigChannels.Target(ik.Id)].Vector;
            var end = bones[ik.BoneId];
            var root = bones[end.ParentId!.Value];
            var delta = target - joints[root.Id].Origin;
            var offset = end.Position + values[RigChannels.Position(end.Id)].Vector;
            var a = RigJoint.Distance(offset);
            var b = end.Length;
            if (a < 1e-10)
            {
                unreachable.Add(ik.Id);
                continue;
            }
            var d = RigJoint.Distance(delta);
            var elbow = ik.Bend * Math.Acos(Math.Clamp((d * d - a * a - b * b) / (2 * a * b), -1, 1));
            var orientation = RigJoint.Direction(offset);
            var aim = d == 0 ? joints[root.Id].Rotation + orientation : RigJoint.Direction(delta);
            var shoulder = aim - RigJoint.Direction(new(a + b * Math.Cos(elbow), b * Math.Sin(elbow)));
            var parent = root.ParentId is { } parentId ? joints[parentId].Rotation : 0;
            Blend(root, shoulder - orientation - parent - root.Rotation);
            Blend(end, elbow * 180 / Math.PI + orientation - end.Rotation);
            joints = Forward(solved ?? values);
            if (d > a + b + 1e-6 || d < Math.Abs(a - b) - 1e-6 ||
                weight == 1 && RigJoint.Distance(joints[end.Id].Transform(new(b, 0)) - target) > 1e-5)
            {
                unreachable.Add(ik.Id);
            }

            void Blend(RigBone bone, double angle)
            {
                solved ??= new(values);
                var key = RigChannels.Rotation(bone.Id);
                var current = solved[key].Scalar;
                solved[key] = current + weight * Math.IEEERemainder(angle - current, 360);
            }
        }
        return new(joints, values, [.. unreachable])
        {
            Layers = layers ?? [],
            Parameters = mixer is null ? new Dictionary<Guid, double>() : new Dictionary<Guid, double>(mixer.State.Parameters)
        };
    }

    private Dictionary<Guid, RigJoint> Forward(Dictionary<string, PropertyValue> values)
    {
        Dictionary<Guid, RigJoint> result = [];
        foreach (var bone in ordered)
        {
            var parent = bone.ParentId is { } id ? result[id] : default;
            var origin = bone.Position + values[RigChannels.Position(bone.Id)].Vector;
            var rotation = Math.Clamp(values[RigChannels.Rotation(bone.Id)].Scalar, bone.MinRotation, bone.MaxRotation);
            result.Add(bone.Id, new(parent.Transform(origin), parent.Rotation + bone.Rotation + rotation));
        }
        return result;
    }

    public Vector2 Skin(RigVertex vertex, RigFrame frame)
    {
        var position = default(Vector2);
        foreach (var weight in vertex.Weights)
        {
            var local = Bind.Joints[weight.BoneId].Inverse(vertex.Position);
            position += frame.Joints[weight.BoneId].Transform(local) * weight.Weight;
        }
        return position;
    }
}
