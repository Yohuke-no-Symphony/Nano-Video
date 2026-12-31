namespace NanoVideo.Core.Projects;

public static class RigMaskWeights
{
    public static Dictionary<string, double>? Resolve(RigMask? mask, RigAsset asset, Dictionary<Guid, Guid>? map = null)
    {
        if (mask is null)
        {
            return null;
        }
        Guid Map(Guid id) => map?.GetValueOrDefault(id, id) ?? id;
        var weights = RigChannels.Defaults(asset).ToDictionary(x => x.Key, _ => mask.DefaultWeight);
        var bones = asset.Bones.ToDictionary(b => b.Id);
        Dictionary<Guid, double> propagated = [];
        foreach (var (id, value) in mask.Bones)
        {
            if (!bones.ContainsKey(Map(id)) || !propagated.TryAdd(Map(id), value))
            {
                throw RigBinding.Invalid(id);
            }
        }
        foreach (var bone in asset.Bones)
        {
            var cursor = bone;
            var remaining = bones.Count;
            while (true)
            {
                if (propagated.TryGetValue(cursor.Id, out var value))
                {
                    weights[RigChannels.Position(bone.Id)] = value;
                    weights[RigChannels.Rotation(bone.Id)] = value;
                    break;
                }
                if (cursor.ParentId is not { } parent)
                {
                    break;
                }
                if (--remaining == 0 || !bones.TryGetValue(parent, out cursor))
                {
                    throw RigBinding.Invalid(parent);
                }
            }
        }
        foreach (var (id, value) in mask.Slots)
        {
            Set(RigChannels.Image(Map(id)), value);
            Set(RigChannels.Opacity(Map(id)), value);
        }
        foreach (var (id, value) in mask.Constraints)
        {
            Set(RigChannels.Target(Map(id)), value);
            Set(RigChannels.Weight(Map(id)), value);
        }
        foreach (var (key, value) in mask.Channels)
        {
            Set(map is null ? key : RigChannels.Map(key, map), value);
        }
        return weights;

        void Set(string channel, double value)
        {
            if (!weights.ContainsKey(channel))
            {
                throw RigBinding.Invalid(channel);
            }
            weights[channel] = value;
        }
    }
}
