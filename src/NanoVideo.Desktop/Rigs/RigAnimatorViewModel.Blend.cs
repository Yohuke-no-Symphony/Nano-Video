using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rigs;

internal sealed partial class RigAnimatorViewModel
{
    private int[] blendPath = [];
    private int blendIndex;
    private RigParameter[] Axes => Parameters.Where(p => p.Kind is RigParameterKind.Float or RigParameterKind.Int).ToArray();

    public RigBlendTree? Blend
    {
        get
        {
            var current = State?.BlendTree;
            foreach (var i in blendPath)
            {
                current = current?.Children.ElementAtOrDefault(i)?.BlendTree;
            }
            return current;
        }
    }

    public bool HasBlend => Blend is not null;
    public bool ShowSamples
    {
        get => field && !IsDirect;
        set => SetProperty(ref field, value);
    }
    public int BlendCount => Blend?.Children.Length ?? 0;
    public string ChildName(RigBlendChild child) => child.BlendTree is { } nested ? BlendLabel(nested.Mode) :
        MotionName(child.AnimationId);
    public string BlendBreadcrumb => string.Join("  ›  ", new[] { Breadcrumb, StateName }.Concat(blendPath.Select(i => $"{i + 1}")));
    public string ChildCommandLabel => UiLanguage.Get(ChildIsTree ? "Animator.EditBlend" : "Animator.ConvertBlend");
    public string ChildTitle => $"{UiLanguage.Get(ChildIsTree ? "Animator.Blend" : "Rig.Motion")}  ·  {ChildIndex + 1}";
    public bool NeedsBlendParameter => !Parameters.Any(p => p.Kind is RigParameterKind.Float or RigParameterKind.Int);
    private string BlendHint
    {
        get
        {
            if (Blend is not { } tree)
            {
                return "";
            }
            var repeated = OneAxis ? tree.Children.DistinctBy(c => c.Threshold).Count() != tree.Children.Length :
                TwoAxes && tree.Children.DistinctBy(c => c.Position).Count() != tree.Children.Length;
            if (repeated)
            {
                return UiLanguage.Get("Animator.Duplicate");
            }
            return Weights.Sum() <= 0 ? UiLanguage.Get("Animator.NeedWeights") : "";
        }
    }
    public bool InBlend => blendPath.Length > 0;
    public bool CanBlend => Axes.Length > 0 && available.Length > 0;
    public bool CanRemoveChild => Blend?.Children.Length > 1;
    public RigBlendChild? Child => Blend?.Children.ElementAtOrDefault(blendIndex);
    public bool ChildIsTree => Child?.BlendTree is not null;
    public bool IsDirect => Blend?.Mode == RigBlendMode.Direct;
    public bool OneAxis => Blend?.Mode == RigBlendMode.Simple1D;
    public bool TwoAxes => HasBlend && !OneAxis && !IsDirect;
    public string[] AxisNames => Axes.Select(p => p.Name).ToArray();
    internal static string BlendLabel(RigBlendMode mode) => UiLanguage.Get("Animator.Blend." + mode);
    public string[] BlendModes => Enum.GetValues<RigBlendMode>().Select(BlendLabel).ToArray();
    public string[] ChildMotions => available.Select(a => a.Path).ToArray();

    private void NormalizeBlend()
    {
        while (InBlend && Blend is null)
        {
            blendPath = blendPath[..^1];
        }
        blendIndex = Math.Clamp(blendIndex, 0, Math.Max(0, (Blend?.Children.Length ?? 1) - 1));
        parameterIndex = Math.Clamp(parameterIndex, 0, Math.Max(0, Parameters.Length - 1));
        conditionIndex = Math.Clamp(conditionIndex, 0, Math.Max(0, Conditions.Length - 1));
    }

    public double[] Weights => Blend is { } tree ? RigBlendWeights.Evaluate(tree,
        Parameters.ToDictionary(p => p.Id, p => PreviewValue(p.Id))) : [];
    public string[] ChildNames
    {
        get
        {
            var weights = Weights;
            return Blend?.Children.Select((c, i) => $"{i + 1}  ·  {weights[i]:P0}  " +
                ChildName(c)).ToArray() ?? [];
        }
    }

    public int ChildIndex
    {
        get => Child is null ? -1 : blendIndex;
        set
        {
            if (!refreshing && value != blendIndex && (uint)value < Blend?.Children.Length)
            {
                blendIndex = value;
                RefreshSelection();
            }
        }
    }

    private void SetBlend(RigBlendTree next)
    {
        if (refreshing || Blend == next || State?.BlendTree is not { } root)
        {
            return;
        }
        RigBlendTree Replace(RigBlendTree tree, int level)
        {
            if (level == blendPath.Length)
            {
                return next;
            }
            var children = tree.Children.ToArray();
            var i = blendPath[level];
            children[i] = children[i] with { BlendTree = Replace(children[i].BlendTree!, level + 1) };
            return tree with { Children = children };
        }
        SetState(State with { BlendTree = Replace(root, 0) });
    }

    private void SetChild(RigBlendChild next)
    {
        if (!refreshing && Blend is { } tree && Child != next)
        {
            var children = tree.Children.ToArray();
            children[blendIndex] = next;
            SetBlend(tree with { Children = children });
        }
    }

    public int BlendMode
    {
        get => (int)(Blend?.Mode ?? 0);
        set
        {
            if (!refreshing && Blend is { } tree && Enum.IsDefined((RigBlendMode)value) && BlendMode != value)
            {
                SetBlend(tree with { Mode = (RigBlendMode)value });
            }
        }
    }

    public int ChildMotion
    {
        get => Array.FindIndex(available, a => a.Id == Child?.AnimationId);
        set
        {
            if (Child is { } child && (uint)value < available.Length && !ChildIsTree)
            {
                SetChild(child with { AnimationId = available[value].Id });
            }
        }
    }

    public int AxisX
    {
        get => Array.FindIndex(Axes, p => p.Id == Blend?.ParameterX);
        set
        {
            if (Blend is { } item && (uint)value < Axes.Length)
            {
                SetBlend(item with { ParameterX = Axes[value].Id });
            }
        }
    }

    public int AxisY
    {
        get => Array.FindIndex(Axes, p => p.Id == Blend?.ParameterY);
        set
        {
            if (Blend is { } item && (uint)value < Axes.Length)
            {
                SetBlend(item with { ParameterY = Axes[value].Id });
            }
        }
    }

    public int DirectAxis
    {
        get => Array.FindIndex(Axes, p => p.Id == Child?.ParameterId);
        set
        {
            if (Child is { } item && (uint)value < Axes.Length)
            {
                SetChild(item with { ParameterId = Axes[value].Id });
            }
        }
    }

    public bool SyncPhase
    {
        get => Blend?.SyncPhase ?? false;
        set
        {
            if (Blend is { } current && value != SyncPhase)
            {
                SetBlend(current with { SyncPhase = value });
            }
        }
    }

    public bool Normalize
    {
        get => Blend?.Normalize ?? false;
        set
        {
            if (Blend is { } current && value != Normalize)
            {
                SetBlend(current with { Normalize = value });
            }
        }
    }
    public double Threshold
    {
        get => Child?.Threshold ?? 0;
        set
        {
            if (Child is { } current && value != Threshold)
            {
                SetChild(current with { Threshold = value });
            }
        }
    }

    public double ChildSpeed
    {
        get => Child?.Speed ?? 1;
        set
        {
            if (Child is { } current && value > 0)
            {
                SetChild(current with { Speed = value });
            }
        }
    }

    public double ChildOffset
    {
        get => Child?.Offset ?? 0;
        set
        {
            if (Child is { } current && value >= 0)
            {
                SetChild(current with { Offset = value });
            }
        }
    }

    public double ChildX { get => Child?.Position.X ?? 0; set => MovePoint(new(value, ChildY)); }
    public double ChildY { get => Child?.Position.Y ?? 0; set => MovePoint(new(ChildX, value)); }

    public void MovePoint(Vector2 point)
    {
        if (Child is { } child && point.IsFinite)
        {
            SetChild(OneAxis ? child with { Threshold = point.X } : child with { Position = point });
        }
    }

    public void PreviewPoint(Vector2 point)
    {
        void Apply(int axis, double value)
        {
            if (Axes.ElementAtOrDefault(axis) is { } p)
            {
                overrides[p.Id] = p.Kind == RigParameterKind.Int ? Math.Round(value) : value;
            }
        }
        Apply(AxisX, point.X);
        if (TwoAxes)
        {
            Apply(AxisY, point.Y);
        }
        Update();
    }

    private RigBlendTree MakeTree(Guid id, RigParameter[] axes) => new(RigBlendMode.Simple1D,
        [new(id) { ParameterId = axes[0].Id }, new(available.FirstOrDefault(a => a.Id != id)?.Id ?? id)
        {
            ParameterId = axes[^1].Id, Threshold = 1, Position = new(1, 0)
        }])
    {
        ParameterX = axes[0].Id, ParameterY = axes[^1].Id
    };

    private RigState WithBlend(RigState node, out RigParameter? parameter)
    {
        var axes = Axes;
        parameter = axes.Length == 0 ? MakeParameter() : null;
        return node with
        {
            AnimationId = Guid.Empty,
            BlendTree = MakeTree(node.AnimationId, parameter is null ? axes : [parameter])
        };
    }

    public void CreateBlend()
    {
        if (!refreshing && Layer is { } layer && State is { } node && IsAction && CanEditAction)
        {
            var states = layer.States.ToArray();
            states[stateIndex] = WithBlend(node, out var parameter);
            InspectState();
            SetLayer(layer with { States = states }, parameter);
        }
    }

    [RelayCommand]
    public void NestBlend()
    {
        if (Child is { } c && !ChildIsTree && CanBlend)
        {
            SetChild(c with { AnimationId = Guid.Empty, BlendTree = MakeTree(c.AnimationId, Axes) });
        }
        if (ChildIsTree)
        {
            blendPath = [.. blendPath, blendIndex];
            blendIndex = 0;
            RefreshSelection();
        }
    }

    [RelayCommand]
    public void ParentBlend()
    {
        if (InBlend)
        {
            blendIndex = blendPath[^1];
            blendPath = blendPath[..^1];
            RefreshSelection();
        }
        else if (EditingBlend)
        {
            SelectNode(stateIndex);
        }
    }

    [RelayCommand]
    public void AddChild()
    {
        if (CanBlend)
        {
            DropChild(available[0].Id);
        }
    }

    public bool CanDropChild(Guid id, int index) => HasBlend && CanBlend && AcceptsAction(id) &&
        (index == -1 || Blend!.Children.ElementAtOrDefault(index) is { BlendTree: null });

    public void DropChild(Guid id, int index = -1, bool nested = false)
    {
        if (!CanDropChild(id, index))
        {
            return;
        }
        if (index >= 0)
        {
            ChildIndex = index;
            ChildMotion = Array.FindIndex(available, asset => asset.Id == id);
            return;
        }
        if (Blend is { } tree && AcceptsAction(id) && CanBlend)
        {
            var x = tree.Children.Max(c => Math.Max(c.Position.X, c.Threshold)) + 1;
            var child = new RigBlendChild(id) { Position = new(x, 0), Threshold = x, ParameterId = Axes[0].Id };
            if (nested)
            {
                child = child with { AnimationId = Guid.Empty, BlendTree = MakeTree(id, Axes) };
            }
            blendIndex = tree.Children.Length;
            SetBlend(tree with { Children = [.. tree.Children, child] });
        }
    }

    public void AddBlendChild()
    {
        if (CanBlend)
        {
            DropChild(available[0].Id, nested: true);
        }
    }

    [RelayCommand]
    public void RemoveChild()
    {
        if (Blend is { } tree && CanRemoveChild)
        {
            SetBlend(tree with { Children = tree.Children.Where((_, i) => i != blendIndex).ToArray() });
        }
    }
}
