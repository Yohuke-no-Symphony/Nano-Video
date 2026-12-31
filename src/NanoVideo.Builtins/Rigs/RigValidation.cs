namespace NanoVideo.Core.Projects;

internal static class RigValidation
{
    internal static bool Mask(RigMask mask) => mask.Id != Guid.Empty && mask.RigId != Guid.Empty &&
        mask.DefaultWeight is >= 0 and <= 1 && Valid(mask.Bones) && Valid(mask.Slots) && Valid(mask.Constraints) &&
        mask.Channels is not null && mask.Channels.All(x => RigChannels.IsChannel(x.Key) && x.Value is >= 0 and <= 1);

    private static bool Valid(Dictionary<Guid, double>? weights) => weights is not null &&
        weights.All(x => x.Key != Guid.Empty && x.Value is >= 0 and <= 1);

    internal static bool Controller(RigAnimator animator)
    {
        if (animator.Id == Guid.Empty || animator.RigId == Guid.Empty || !Positive(animator.Duration) ||
            animator.Layers is not { Length: > 0 } || animator.Parameters is null)
        {
            return false;
        }
        Dictionary<Guid, RigParameter> parameters = [];
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        foreach (var parameter in animator.Parameters)
        {
            if (parameter is null || parameter.Id == Guid.Empty || string.IsNullOrWhiteSpace(parameter.Name) ||
                !names.Add(parameter.Name) || !parameters.TryAdd(parameter.Id, parameter) ||
                !parameter.Accepts(parameter.DefaultValue))
            {
                return false;
            }
        }
        HashSet<Guid> layers = [Guid.Empty];
        foreach (var layer in animator.Layers)
        {
            if (layer is null || !layers.Add(layer.Id) || string.IsNullOrWhiteSpace(layer.Name) ||
                layer.Weight is not (>= 0 and <= 1) || !Enum.IsDefined(layer.Mode) || layer.MaskId == Guid.Empty ||
                !Layout(layer.EntryPosition, layer.AnyPosition, layer.ExitPosition) ||
                !Machine(layer.InitialState, layer.States, layer.Transitions, [Guid.Empty], [], layer.Mode,
                    parameters, animator.Duration))
            {
                return false;
            }
        }
        return true;
    }

    private static bool Layout(Vector2? entry, Vector2? any, Vector2? exit) =>
        entry?.IsFinite != false && any?.IsFinite != false && exit?.IsFinite != false;

    private static bool Positive(double x) => double.IsFinite(x) && x > 0;
    private static bool Nonnegative(double x) => double.IsFinite(x) && x >= 0;

    private static bool Machine(Guid entry, RigState[] states, RigTransition[] edges, HashSet<Guid> ids, HashSet<Guid> transitions,
        RigLayerMode mode, Dictionary<Guid, RigParameter> parameters, double duration)
    {
        if (states is not { Length: > 0 } || edges is null)
        {
            return false;
        }
        Dictionary<Guid, RigState> local = [];
        foreach (var state in states)
        {
            if (state is null || !ids.Add(state.Id) || string.IsNullOrWhiteSpace(state.Name) ||
                !Positive(state.Speed) || !Nonnegative(state.Offset) ||
                !double.IsFinite(state.Offset + state.Speed * duration) || state.Position?.IsFinite == false ||
                (state.BlendTree is not null ? 1 : 0) + (state.SubMachine is not null ? 1 : 0) +
                (state.AnimationId != Guid.Empty ? 1 : 0) != 1)
            {
                return false;
            }
            if (state.SubMachine is { } inner && (!Layout(inner.EntryPosition, inner.AnyPosition, inner.ExitPosition) ||
                !Machine(inner.InitialState, inner.States, inner.Transitions, ids, transitions, mode, parameters, duration)))
            {
                return false;
            }
            if (state.BlendTree is { } tree && !Tree(tree, parameters))
            {
                return false;
            }
            local.Add(state.Id, state);
        }
        if (!local.ContainsKey(entry))
        {
            return false;
        }
        var end = 0d;
        var previous = -1d;
        foreach (var edge in edges)
        {
            if (edge is null || edge.Id != Guid.Empty && !transitions.Add(edge.Id) ||
                !Endpoint(edge.From, edge.SourceStateId) || !Endpoint(edge.To, edge.DestinationStateId) ||
                !Nonnegative(edge.At) || !Nonnegative(edge.Fade) || !Nonnegative(edge.Offset) ||
                !Enum.IsDefined(edge.Interruption) || edge.ExitTime is { } exit && !Nonnegative(exit) ||
                edge.Conditions is null || edge.Conditions.Any(c => !Valid(c, parameters)))
            {
                return false;
            }
            if (mode == RigLayerMode.Timed && (edge.At <= previous || edge.At < end ||
                edge.At + (edge.NormalizedFade ? 0 : edge.Fade) > duration))
            {
                return false;
            }
            previous = edge.At;
            end = edge.At + (edge.NormalizedFade ? 0 : edge.Fade);
        }
        return true;

        bool Endpoint(Guid id, Guid? descendant)
        {
            if (id == Guid.Empty)
            {
                return descendant is null;
            }
            return local.TryGetValue(id, out var node) && (descendant is null ||
                node.SubMachine is { } child && RigResources.States(child.States).Any(s => s.Id == descendant));
        }
    }

    private static bool Valid(RigCondition c, Dictionary<Guid, RigParameter> parameters)
    {
        if (c is null || !parameters.TryGetValue(c.ParameterId, out var p) || !Enum.IsDefined(c.Comparison) ||
            !double.IsFinite(c.Value))
        {
            return false;
        }
        return p.Kind switch
        {
            RigParameterKind.Bool => c.Comparison is RigComparison.True or RigComparison.False,
            RigParameterKind.Trigger => c.Comparison == RigComparison.True,
            _ => c.Comparison is not (RigComparison.True or RigComparison.False) && p.Accepts(c.Value)
        };
    }

    private static bool Tree(RigBlendTree tree, Dictionary<Guid, RigParameter> parameters)
    {
        bool Numeric(Guid id) => parameters.TryGetValue(id, out var p) && p.Kind is RigParameterKind.Float or RigParameterKind.Int;
        if (tree.Children is not { Length: > 0 } || !Enum.IsDefined(tree.Mode) ||
            tree.Mode != RigBlendMode.Direct && !Numeric(tree.ParameterX) ||
            tree.Mode is not (RigBlendMode.Simple1D or RigBlendMode.Direct) && !Numeric(tree.ParameterY))
        {
            return false;
        }
        HashSet<double> thresholds = [];
        HashSet<Vector2> points = [];
        foreach (var child in tree.Children)
        {
            if (child is null || !Positive(child.Speed) || !Nonnegative(child.Offset) || !child.Position.IsFinite ||
                !double.IsFinite(child.Threshold) || child.AnimationId == Guid.Empty != (child.BlendTree is not null) ||
                child.BlendTree is { } nested && !Tree(nested, parameters))
            {
                return false;
            }
            if (tree.Mode == RigBlendMode.Simple1D ? !thresholds.Add(child.Threshold) :
                tree.Mode == RigBlendMode.Direct ? !Numeric(child.ParameterId) : !points.Add(child.Position))
            {
                return false;
            }
        }
        return true;
    }
}
