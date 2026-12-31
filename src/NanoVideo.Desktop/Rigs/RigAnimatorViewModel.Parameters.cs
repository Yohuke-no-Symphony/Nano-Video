using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rigs;

internal sealed partial class RigAnimatorViewModel
{
    private int parameterIndex;
    private int conditionIndex;
    private readonly Dictionary<Guid, double> overrides = [];
    private readonly Dictionary<Guid, SortedSet<double>> pulses = [];
    private readonly HashSet<Guid> boundParameters = [];
    private bool boundAsPose;
    private (Guid Active, Track[] Tracks, TimelineDocument[] Timelines)? bindingInputs;

    public RigParameter[] Parameters => Draft.Controller?.Parameters ?? [];
    public RigParameter? Parameter => Parameters.ElementAtOrDefault(parameterIndex);
    public string[] ParameterNames => Parameters.Select(p => p.Name).ToArray();
    public string[] ParameterKinds => Enum.GetNames<RigParameterKind>()
        .Select(kind => UiLanguage.Get("Animator.Parameter." + kind)).ToArray();
    public bool HasParameter => Parameter is not null;
    public bool IsInteger => Parameter?.Kind == RigParameterKind.Int;
    public bool Numeric => Parameter?.Kind is RigParameterKind.Float or RigParameterKind.Int;
    public bool Trigger => Parameter?.Kind == RigParameterKind.Trigger;
    public bool Boolean => Parameter?.Kind == RigParameterKind.Bool;
    public bool CanRemoveParameter => Parameter is { } current && !References(current.Id);

    public int ParameterIndex
    {
        get => Parameter is null ? -1 : parameterIndex;
        set
        {
            if (!refreshing && value != parameterIndex && (uint)value < Parameters.Length)
            {
                parameterIndex = value;
                RefreshSelection();
            }
        }
    }

    public int ParameterKind
    {
        get => (int)(Parameter?.Kind ?? 0);
        set
        {
            if (CanRemoveParameter && Parameter is { } p && value != ParameterKind && Enum.IsDefined((RigParameterKind)value))
            {
                SetParameter(p with { Kind = (RigParameterKind)value, DefaultValue = 0 });
            }
        }
    }

    public string ParameterName
    {
        get => Parameter?.Name ?? "";
        set
        {
            if (Parameter is { } current && !string.IsNullOrWhiteSpace(value) && !Parameters.Any(x => x.Id != current.Id && string.Equals(x.Name, value, StringComparison.OrdinalIgnoreCase)))
            {
                SetParameter(current with { Name = value });
            }
        }
    }

    public double DefaultNumber
    {
        get => Parameter?.DefaultValue ?? 0;
        set
        {
            if (Parameter is { } current && current.Accepts(value))
            {
                SetParameter(current with { DefaultValue = value });
            }
        }
    }

    public bool DefaultFlag { get => DefaultNumber != 0; set => DefaultNumber = value ? 1 : 0; }

    private bool References(Guid id)
    {
        bool Uses(RigBlendTree t) => t.ParameterX == id || t.ParameterY == id ||
            t.Children.Any(c => c.ParameterId == id || c.BlendTree is { } tree && Uses(tree));
        bool Contains(RigState[] nodes, RigTransition[] edges) =>
            edges.Any(t => t.Conditions.Any(c => c.ParameterId == id)) ||
            nodes.Any(s => s.BlendTree is { } t && Uses(t) || s.SubMachine is { } m && Contains(m.States, m.Transitions));
        return Draft.Controller!.Layers.Any(l => Contains(l.States, l.Transitions)) || IsBound(id);
    }

    private static (Guid Active, Track[] Tracks, TimelineDocument[] Timelines) BindingInputs(ProjectDocument current) =>
        (current.TimelineId, current.Sequence.Tracks, current.Timelines);

    private bool IsBound(Guid id)
    {
        RefreshBindings();
        return boundParameters.Contains(id);
    }

    private void RefreshBindings()
    {
        var current = project();
        var inputs = BindingInputs(current);
        if (bindingInputs != inputs)
        {
            // Parameter selection and draft edits can query this repeatedly without changing any clips.
            boundParameters.Clear();
            boundAsPose = false;
            foreach (var sequence in ProjectReferences.Sequences(current))
            {
                foreach (var clip in sequence.Tracks.SelectMany(track => track.Clips))
                {
                    Add(clip.Rig);
                    foreach (var saved in clip.SuspendedRigs ?? [])
                    {
                        Add(saved.Instance);
                    }
                }
            }
            bindingInputs = inputs;
        }

        void Add(RigInstance? rig)
        {
            boundAsPose |= rig?.PoseId == Draft.Id;
            if (rig?.AnimationId == Draft.Id)
            {
                foreach (var binding in rig.Parameters)
                {
                    boundParameters.Add(binding.ParameterId);
                }
            }
        }
    }

    private void SetParameter(RigParameter next)
    {
        if (!refreshing && Draft.Controller is { } controller && Parameter != next)
        {
            var items = Parameters.ToArray();
            items[parameterIndex] = next;
            Edit(Draft with { Controller = controller with { Parameters = items } });
        }
    }

    private RigParameter MakeParameter()
    {
        var number = Parameters.Length + 1;
        while (ParameterNames.Contains("Parameter" + number, StringComparer.OrdinalIgnoreCase))
        {
            number++;
        }
        return new(Guid.NewGuid(), "Parameter" + number, RigParameterKind.Float);
    }

    [RelayCommand]
    public void AddParameter() => AddParameter(RigParameterKind.Float);

    public void AddParameter(RigParameterKind kind)
    {
        if (Draft.Controller is { } controller)
        {
            var p = MakeParameter() with { Kind = kind };
            parameterIndex = Parameters.Length;
            Edit(Draft with { Controller = controller with { Parameters = [.. Parameters, p] } });
        }
    }

    [RelayCommand]
    public void RemoveParameter()
    {
        if (CanRemoveParameter && Draft.Controller is { } controller)
        {
            var items = Parameters.Where((_, i) => i != parameterIndex).ToArray();
            parameterIndex = Math.Max(0, parameterIndex - 1);
            Edit(Draft with { Controller = controller with { Parameters = items } });
        }
    }

    public bool PreviewFlag { get => PreviewNumber != 0; set => PreviewNumber = value ? 1 : 0; }

    public double PreviewNumber
    {
        get => Parameter is { } p ? PreviewValue(p.Id) : 0;
        set
        {
            if (!refreshing && Parameter is { } p && p.Accepts(value) && PreviewNumber != value)
            {
                overrides[p.Id] = value;
                Update();
            }
        }
    }

    public double PreviewValue(Guid id) => Frame?.Parameters.GetValueOrDefault(id) ??
        overrides.GetValueOrDefault(id, Parameters.FirstOrDefault(p => p.Id == id)?.DefaultValue ?? 0);

    [RelayCommand]
    public void Pulse()
    {
        if (Parameter is { Kind: RigParameterKind.Trigger } p)
        {
            if (!pulses.TryGetValue(p.Id, out var times))
            {
                pulses.Add(p.Id, times = []);
            }
            times.Add(Math.Floor(PreviewTime / FrameStep) * FrameStep);
            Update();
        }
    }

    [RelayCommand]
    public void ResetPreview()
    {
        overrides.Clear();
        pulses.Clear();
        Update();
    }

    private RigInstance PreviewInstance()
    {
        List<RigParameterBinding> inputs = [];
        foreach (var p in Parameters)
        {
            if (p.Kind == RigParameterKind.Trigger && pulses.TryGetValue(p.Id, out var times))
            {
                var keys = new SortedDictionary<double, double>();
                foreach (var time in times)
                {
                    keys[time] = 1;
                    keys[time + FrameStep] = 0;
                }
                inputs.Add(new(p.Id, RigParameterSource.Curve)
                {
                    Keys = keys.Select(k => new Keyframe(k.Key, k.Value)).ToArray()
                });
            }
            else if (overrides.TryGetValue(p.Id, out var value) && p.Accepts(value))
            {
                inputs.Add(new(p.Id, RigParameterSource.Constant, value));
            }
        }
        return instance with { Parameters = [.. inputs] };
    }

    public bool HasExit
    {
        get => Transition?.ExitTime.HasValue == true;
        set
        {
            if (Transition is { } edge && value != HasExit)
            {
                SetTransition(edge with { ExitTime = value ? 1 : null });
            }
        }
    }

    public double ExitTime
    {
        get => Transition?.ExitTime ?? 0;
        set
        {
            if (Transition is { } current && HasExit && value >= 0)
            {
                SetTransition(current with { ExitTime = value });
            }
        }
    }

    public double FadeOffset
    {
        get => Transition?.Offset ?? 0;
        set
        {
            if (Transition is { } current && value >= 0)
            {
                SetTransition(current with { Offset = value });
            }
        }
    }

    public bool NormalizedFade
    {
        get => Transition?.NormalizedFade ?? false;
        set
        {
            if (Transition is { } current && value != NormalizedFade)
            {
                SetTransition(current with { NormalizedFade = value });
            }
        }
    }

    public bool CanTransitionToSelf
    {
        get => Transition?.CanTransitionToSelf ?? false;
        set
        {
            if (Transition is { } current && value != CanTransitionToSelf)
            {
                SetTransition(current with { CanTransitionToSelf = value });
            }
        }
    }

    public bool Linear
    {
        get => Transition?.Linear ?? false;
        set
        {
            if (Transition is { } current && value != Linear)
            {
                SetTransition(current with { Linear = value });
            }
        }
    }

    public bool OrderedInterruption
    {
        get => Transition?.OrderedInterruption ?? false;
        set
        {
            if (Transition is { } current && value != OrderedInterruption)
            {
                SetTransition(current with { OrderedInterruption = value });
            }
        }
    }

    public string[] Interruptions => Enum.GetNames<RigInterruption>().Select(k => UiLanguage.Get("Animator." + k)).ToArray();
    public int Interruption
    {
        get => (int)(Transition?.Interruption ?? 0);
        set
        {
            if (Transition is { } t && (uint)value < Interruptions.Length)
            {
                SetTransition(t with { Interruption = (RigInterruption)value });
            }
        }
    }

    private RigState[] Descendants(Guid? parent) =>
        Layer?.States.FirstOrDefault(s => s.Id == parent)?.SubMachine is { } m ? RigResources.States(m.States).ToArray() : [];

    private RigState[] SourceNodes => Descendants(Transition?.From);
    public bool HasSourceNodes => SourceNodes.Length > 0;
    public string[] SourceEntries => [UiLanguage.Get("Animator.None"), .. SourceNodes.Select(s => s.Name)];
    public int SourceEntry
    {
        get => Array.FindIndex(SourceNodes, n => n.Id == Transition?.SourceStateId) + 1;
        set
        {
            if (Transition is { } t && (uint)value <= SourceNodes.Length)
            {
                SetTransition(t with { SourceStateId = value == 0 ? null : SourceNodes[value - 1].Id });
            }
        }
    }

    private RigState[] DestinationNodes => Descendants(Transition?.To);
    public bool HasDestinationNodes => DestinationNodes.Length > 0;
    public string[] DestinationEntries => [UiLanguage.Get("Animator.None"), .. DestinationNodes.Select(s => s.Name)];
    public int DestinationEntry
    {
        get => Array.FindIndex(DestinationNodes, n => n.Id == Transition?.DestinationStateId) + 1;
        set
        {
            if (Transition is { } t && (uint)value <= DestinationNodes.Length)
            {
                SetTransition(t with { DestinationStateId = value == 0 ? null : DestinationNodes[value - 1].Id });
            }
        }
    }

    public RigCondition[] Conditions => Transition?.Conditions ?? [];
    public RigCondition? Condition => Conditions.ElementAtOrDefault(conditionIndex);
    public bool HasCondition => Condition is not null;
    public string[] ConditionNames => Conditions.Select(c =>
        $"{Parameters.FirstOrDefault(p => p.Id == c.ParameterId)?.Name}  {Symbol(c.Comparison)}" +
        (c.Comparison is RigComparison.True or RigComparison.False ? "" : $"  {c.Value:0.####}")).ToArray();

    public int ConditionIndex
    {
        get => HasCondition ? conditionIndex : -1;
        set
        {
            if (!refreshing && (uint)value < Conditions.Length && value != conditionIndex)
            {
                conditionIndex = value;
                RefreshSelection();
            }
        }
    }

    private static RigCondition Test(RigParameter p) => new(p.Id,
        p.Kind is RigParameterKind.Bool or RigParameterKind.Trigger ? RigComparison.True : RigComparison.Greater);

    [RelayCommand]
    public void AddCondition()
    {
        if (Parameter is { } p && Transition is { } t)
        {
            conditionIndex = Conditions.Length;
            SetTransition(t with { Conditions = [.. Conditions, Test(p)] });
        }
    }

    [RelayCommand]
    public void RemoveCondition()
    {
        if (Transition is { } t && HasCondition)
        {
            var remaining = Conditions.Where((_, i) => i != conditionIndex).ToArray();
            conditionIndex = Math.Max(0, conditionIndex - 1);
            SetTransition(t with { Conditions = remaining });
        }
    }

    private void SetCondition(RigCondition next)
    {
        if (Transition is { } t && HasCondition && Condition != next)
        {
            var items = Conditions.ToArray();
            items[conditionIndex] = next;
            SetTransition(t with { Conditions = items });
        }
    }

    public int ConditionParameter
    {
        get => Array.FindIndex(Parameters, p => p.Id == Condition?.ParameterId);
        set
        {
            if ((uint)value < Parameters.Length && value != ConditionParameter)
            {
                SetCondition(Test(Parameters[value]));
            }
        }
    }

    private RigParameter? Tested => Parameters.ElementAtOrDefault(ConditionParameter);
    public bool CompareNumber => Tested?.Kind is RigParameterKind.Int or RigParameterKind.Float;
    public bool CompareInt => Tested?.Kind == RigParameterKind.Int;
    private RigComparison[] Comparisons => Tested?.Kind switch
    {
        RigParameterKind.Bool => [RigComparison.True, RigComparison.False],
        RigParameterKind.Trigger => [RigComparison.True],
        _ => [RigComparison.Greater, RigComparison.Less, RigComparison.Equal, RigComparison.NotEqual]
    };

    private static string Symbol(RigComparison comparison) => comparison switch
    {
        RigComparison.Greater => ">",
        RigComparison.Less => "<",
        RigComparison.Equal => "=",
        RigComparison.NotEqual => "≠",
        _ => UiLanguage.Get("Animator." + comparison)
    };

    public string[] ComparisonNames => Comparisons.Select(Symbol).ToArray();
    public int ComparisonIndex
    {
        get => Array.FindIndex(Comparisons, c => c == Condition?.Comparison);
        set
        {
            if (Condition is { } c && (uint)value < Comparisons.Length)
            {
                SetCondition(c with { Comparison = Comparisons[value] });
            }
        }
    }

    public double ConditionValue
    {
        get => Condition?.Value ?? 0;
        set
        {
            if (Condition is { } current && Tested?.Accepts(value) == true)
            {
                SetCondition(current with { Value = value });
            }
        }
    }
}
