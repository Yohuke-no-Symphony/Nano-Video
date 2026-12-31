namespace NanoVideo.Core.Projects;

internal sealed class RigMotionSampler(Dictionary<Guid, RigAnimation> motions)
{
    internal VideoTime Duration(RigState state, IReadOnlyDictionary<Guid, double> parameters) =>
        Duration(state.AnimationId, state.BlendTree, parameters);

    private VideoTime Duration(Guid id, RigBlendTree? tree, IReadOnlyDictionary<Guid, double> parameters)
    {
        if (tree is null)
        {
            return motions[id].Duration;
        }
        var weights = RigBlendWeights.Evaluate(tree, parameters);
        var sum = VideoTime.Zero;
        var total = 0d;
        var active = false;
        for (var i = 0; i < weights.Length; i++)
        {
            var child = tree.Children[i];
            var weight = weights[i];
            if (weight > 0)
            {
                active = true;
                var duration = Duration(child.AnimationId, child.BlendTree, parameters);
                // Static poses contribute values, but have no cycle to synchronize.
                if (duration == 0)
                {
                    continue;
                }
                sum += weight * duration / child.Speed;
                total += weight;
            }
        }
        if (!active)
        {
            var first = tree.Children[0];
            return Duration(first.AnimationId, first.BlendTree, parameters) / first.Speed;
        }
        return total > 0 ? sum / total : VideoTime.Zero;
    }

    internal RigPoseMix Sample(RigStateSample sample, VideoTime clock, IReadOnlyDictionary<Guid, double> parameters)
    {
        var current = sample.State;
        var time = sample.Elapsed(clock);
        var output = new RigPoseMix();
        Add(current.AnimationId, current.BlendTree, time, current.Loop, parameters, 1, output);
        return output;
    }

    private void Add(Guid id, RigBlendTree? tree, VideoTime time, bool loop, IReadOnlyDictionary<Guid, double> parameters,
        double weight, RigPoseMix output)
    {
        if (tree is null)
        {
            var motion = motions[id];
            var local = loop && motion.Duration > 0 ? time % motion.Duration : Math.Clamp(time, 0, motion.Duration);
            var leaf = new RigPoseMix();
            leaf.Motions.Add(id, 1);
            foreach (var curve in motion.Curves)
            {
                leaf.Channels.Add(curve.Property, new(curve.EvaluateValue(local), 1, 1));
            }
            output.Append(leaf, weight);
            return;
        }
        var weights = RigBlendWeights.Evaluate(tree, parameters);
        var duration = Duration(id, tree, parameters);
        var phase = duration > 0 ? (loop ? time % duration : Math.Min(time, duration)) / duration : 0;
        for (var i = 0; i < weights.Length; i++)
        {
            if (weights[i] <= 0)
            {
                continue;
            }
            var child = tree.Children[i];
            var childTime = tree.SyncPhase ? phase * Duration(child.AnimationId, child.BlendTree, parameters)
                : time * child.Speed;
            Add(child.AnimationId, child.BlendTree, childTime + child.Offset, loop, parameters, weight * weights[i], output);
        }
    }
}
