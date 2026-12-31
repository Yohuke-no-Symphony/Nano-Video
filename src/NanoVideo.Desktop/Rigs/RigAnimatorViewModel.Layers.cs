using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rigs;

internal sealed partial class RigAnimatorViewModel
{
    private ProjectResource[] available = [];
    private int layerIndex;
    private int stateIndex;
    private int transitionIndex;
    private RigAnimationLayer? listedLayer;
    private RigState[]? listedStates;
    private Guid? listedMissingAction;
    private string? listLanguage;


    public RigAnimationLayer? RootLayer => Draft.Controller?.Layers.ElementAtOrDefault(layerIndex);
    public RigState? State => Layer?.States.ElementAtOrDefault(stateIndex);
    public RigTransition? Transition => Layer?.Transitions.ElementAtOrDefault(transitionIndex);
    public bool HasTransition => Transition is not null;
    public bool CanAddState => available.Length > 0;
    public bool CanEditAction => State is { } state && available.Any(r => r.Id == state.AnimationId);
    public bool CanRemoveLayer => Draft.Controller?.Layers.Length > 1;
    public bool CanRemoveState => Layer?.States.Length > 1;
    public RigListEntry[] LayerRows { get; private set; } = [];
    public RigListEntry[] StateRows { get; private set; } = [];
    public RigListEntry[] EventRows { get; private set; } = [];
    public string[] StateNames { get; private set; } = [];
    public string[] ToNames { get; private set; } = [];
    public string[] FromNames { get; private set; } = [];
    public string[] MotionNames { get; private set; } = [];
    public string[] TransitionNames { get; private set; } = [];
    public string? SelectedEntry => StateNames.ElementAtOrDefault(InitialStateIndex);
    public string? SelectedMotion => MotionNames.ElementAtOrDefault(MotionIndex);
    public string? SelectedFrom => FromNames.ElementAtOrDefault(FromIndex);
    public string? SelectedTo => ToNames.ElementAtOrDefault(ToIndex);

    public int LayerIndex
    {
        get => Layer is null ? -1 : layerIndex;
        set
        {
            if (!refreshing && (uint)value < Draft.Controller?.Layers.Length && value != layerIndex)
            {
                layerIndex = value;
                NavigateRoot();
                stateIndex = transitionIndex = 0;
                RefreshSelection();
            }
        }
    }

    public int StateIndex
    {
        get => State is null ? -1 : stateIndex;
        set
        {
            if (!refreshing && (uint)value < Layer?.States.Length && value != stateIndex)
            {
                stateIndex = value;
                InspectState();
                RefreshSelection();
            }
        }
    }

    public int TransitionIndex
    {
        get => Transition is null ? -1 : transitionIndex;
        set
        {
            if (!refreshing && (uint)value < Layer?.Transitions.Length && value != transitionIndex)
            {
                transitionIndex = value;
                InspectEdge();
                RefreshSelection();
            }
        }
    }

    public string LayerName
    {
        get => Layer?.Name ?? "";
        set
        {
            if (Layer is { } layer && !string.IsNullOrWhiteSpace(value))
            {
                SetLayer(layer with { Name = value });
            }
        }
    }

    public bool Muted
    {
        get => Layer?.Muted ?? false;
        set
        {
            if (Layer is { } layer)
            {
                SetLayer(layer with { Muted = value });
            }
        }
    }

    public bool Additive
    {
        get => Layer?.Additive ?? false;
        set
        {
            if (Layer is { } layer)
            {
                SetLayer(layer with { Additive = value });
            }
        }
    }

    public double Weight
    {
        get => Layer?.Weight ?? 0;
        set
        {
            if (Layer is { } layer && value is >= 0 and <= 1)
            {
                SetLayer(layer with { Weight = value });
            }
        }
    }

    public string StateName
    {
        get => State?.Name ?? "";
        set
        {
            if (State is { } state && !string.IsNullOrWhiteSpace(value))
            {
                SetState(state with { Name = value });
            }
        }
    }

    public bool Loop
    {
        get => State?.Loop ?? false;
        set
        {
            if (State is { } state)
            {
                SetState(state with { Loop = value });
            }
        }
    }

    public bool SyncToSource
    {
        get => State?.SyncToSource ?? false;
        set
        {
            if (State is { } state)
            {
                SetState(state with { SyncToSource = value });
            }
        }
    }

    public double Speed
    {
        get => State?.Speed ?? 1;
        set
        {
            if (State is { } state && value > 0 && double.IsFinite(value))
            {
                SetState(state with { Speed = value });
            }
        }
    }

    public double Offset
    {
        get => State?.Offset ?? 0;
        set
        {
            if (State is { } state && value >= 0 && double.IsFinite(value))
            {
                SetState(state with { Offset = value });
            }
        }
    }

    public int MotionIndex
    {
        get => State is not { } state ? -1 : CanEditAction
            ? Array.FindIndex(available, r => r.Id == state.AnimationId) : available.Length;
        set
        {
            if (State is { } state && (uint)value < available.Length)
            {
                SetState(state with { AnimationId = available[value].Id, BlendTree = null, SubMachine = null });
            }
        }
    }

    public int InitialStateIndex
    {
        get => Layer is { } layer ? Array.FindIndex(layer.States, s => s.Id == layer.InitialState) : -1;
        set
        {
            if (Layer is { } layer && (uint)value < layer.States.Length)
            {
                SetLayer(layer with { InitialState = layer.States[value].Id });
            }
        }
    }

    public int FromIndex
    {
        get => Layer is { } layer && Transition is { } t ? Array.FindIndex(layer.States, s => s.Id == t.From) + 1 : -1;
        set
        {
            if (Layer is { } layer && Transition is { } t && (uint)value <= layer.States.Length)
            {
                SetTransition(t with { SourceStateId = null, From = value == 0 ? Guid.Empty : layer.States[value - 1].Id });
            }
        }
    }

    public int ToIndex
    {
        get => Layer is { } layer && Transition is { } t ? t.To == Guid.Empty ? layer.States.Length : Array.FindIndex(layer.States, s => s.Id == t.To) : -1;
        set
        {
            if (Layer is { } layer && Transition is { } t && (uint)value <= layer.States.Length)
            {
                SetTransition(t with { DestinationStateId = null, To = value == layer.States.Length ? Guid.Empty : layer.States[value].Id });
            }
        }
    }

    public double At
    {
        get => Transition?.At ?? 0;
        set
        {
            if (Transition is { } t && value >= 0 && double.IsFinite(value))
            {
                SetTransition(t with { At = value });
            }
        }
    }

    public double Fade
    {
        get => Transition?.Fade ?? 0;
        set
        {
            if (Transition is { } t && value >= 0 && double.IsFinite(value))
            {
                SetTransition(t with { Fade = value });
            }
        }
    }

    private void SetLayer(RigAnimationLayer next, RigParameter? parameter = null)
    {
        if (!refreshing && Draft.Controller is { } animator && Layer != next)
        {
            var layers = animator.Layers.ToArray();
            layers[layerIndex] = WriteMachine(next);
            if (parameter is not null)
            {
                parameterIndex = animator.Parameters.Length;
                animator = animator with { Parameters = [.. animator.Parameters, parameter] };
            }
            Edit(Draft with { Controller = animator with { Layers = layers } });
        }
    }

    private void SetState(RigState next)
    {
        if (!refreshing && Layer is { } layer && State != next)
        {
            var states = layer.States.ToArray();
            states[stateIndex] = next;
            SetLayer(layer with { States = states });
        }
    }

    private void SetTransition(RigTransition next)
    {
        if (!refreshing && Layer is { } layer && Transition != next)
        {
            var transitions = layer.Transitions.ToArray();
            transitions[transitionIndex] = next;
            if (IsTimed)
            {
                transitions = transitions.OrderBy(t => t.At).ToArray();
            }
            transitionIndex = Array.FindIndex(transitions, t => ReferenceEquals(t, next));
            SetLayer(layer with { Transitions = transitions });
        }
    }

    internal static RigAnimationLayer CreateLayer(int number, Guid animationId)
    {
        var state = new RigState(Guid.NewGuid(), UiLanguage.Get("RigAnimator.State") + " 1", animationId);
        return new(Guid.NewGuid(), UiLanguage.Get("RigAnimator.Layer") + " " + number, state.Id, [state], []);
    }

    [RelayCommand]
    public void AddLayer()
    {
        if (Draft.Controller is { } animator && available.Length > 0)
        {
            var layer = CreateLayer(animator.Layers.Length + 1, CanEditAction ? State!.AnimationId : available[0].Id);
            NavigateRoot();
            layerIndex = animator.Layers.Length;
            stateIndex = transitionIndex = 0;
            Edit(Draft with { Controller = animator with { Layers = [.. animator.Layers, layer] } });
        }
    }

    [RelayCommand]
    public void RemoveLayer()
    {
        if (Draft.Controller is { } animator && CanRemoveLayer)
        {
            NavigateRoot();
            var layers = animator.Layers.Where((_, i) => i != layerIndex).ToArray();
            stateIndex = transitionIndex = 0;
            Edit(Draft with { Controller = animator with { Layers = layers } });
        }
    }

    [RelayCommand]
    public void MoveUp() => Move(-1);

    [RelayCommand]
    public void MoveDown() => Move(1);

    private void Move(int delta)
    {
        var next = layerIndex + delta;
        if (Draft.Controller is { } animator && (uint)next < animator.Layers.Length)
        {
            var layers = animator.Layers.ToArray();
            (layers[layerIndex], layers[next]) = (layers[next], layers[layerIndex]);
            layerIndex = next;
            Edit(Draft with { Controller = animator with { Layers = layers } });
        }
    }

    [RelayCommand]
    public void AddState() => AddNode(false);

    public void AddNode(bool blend, Vector2? position = null)
    {
        if (!refreshing && Layer is { } layer && available.Length > 0)
        {
            var motion = available.FirstOrDefault(a => layer.States.All(s => s.AnimationId != a.Id)) ?? available[0];
            InspectState();
            stateIndex = layer.States.Length;
            var label = UiLanguage.Get(blend ? "Animator.Blend" : "RigAnimator.State");
            var added = new RigState(Guid.NewGuid(), $"{label} {stateIndex + 1}", motion.Id) { Position = position };
            RigParameter? parameter = null;
            if (blend)
            {
                added = WithBlend(added, out parameter);
            }
            SetLayer(layer with { States = [.. layer.States, added] }, parameter);
        }
    }

    [RelayCommand]
    public void RemoveState()
    {
        if (Layer is { } layer && State is { } state && CanRemoveState)
        {
            RemoveNodes([state.Id]);
        }
    }

    [RelayCommand]
    public void AddTransition()
    {
        if (Layer is { } layer && State is { } state && CanRemoveState)
        {
            var to = state.Id == layer.InitialState ? layer.States.First(s => s.Id != state.Id).Id : state.Id;
            Connect(Guid.Empty, to);
        }
    }

    [RelayCommand]
    public void RemoveTransition()
    {
        if (Layer is { } layer && Transition is not null)
        {
            SetLayer(layer with { Transitions = layer.Transitions.Where((_, i) => i != transitionIndex).ToArray() });
        }
    }

    private void RefreshSelection()
    {
        refreshing = true;
        try
        {
            RefreshLayers(selectionOnly: true);
            RefreshMask();
            OnPropertyChanged(string.Empty);
            NotifyLayerSelection();
        }
        finally
        {
            refreshing = false;
            Redraw?.Invoke();
        }
    }

    private void NotifyLayerSelection()
    {
        blendFeedback.SetIssue(EditingBlend ? BlendHint : null, "Warning");
        OnPropertyChanged(nameof(LayerIndex));
        OnPropertyChanged(nameof(StateIndex));
        OnPropertyChanged(nameof(SelectedNodeIndex));
        OnPropertyChanged(nameof(SelectedEdgeIndex));
        OnPropertyChanged(nameof(TransitionIndex));
        OnPropertyChanged(nameof(SelectedEntry));
        OnPropertyChanged(nameof(SelectedMotion));
        OnPropertyChanged(nameof(SelectedFrom));
        OnPropertyChanged(nameof(SelectedTo));
        OnPropertyChanged(nameof(InitialStateIndex));
        OnPropertyChanged(nameof(MotionIndex));
        OnPropertyChanged(nameof(FromIndex));
        OnPropertyChanged(nameof(ToIndex));
        OnPropertyChanged(nameof(LayerMode));
        OnPropertyChanged(nameof(MaskIndex));
        OnPropertyChanged(nameof(MaskRow));
        OnPropertyChanged(nameof(RepeatedIndex));
        OnPropertyChanged(nameof(Interruption));
        OnPropertyChanged(nameof(SourceEntry));
        OnPropertyChanged(nameof(DestinationEntry));
        OnPropertyChanged(nameof(ConditionIndex));
        OnPropertyChanged(nameof(ConditionParameter));
        OnPropertyChanged(nameof(ComparisonIndex));
        OnPropertyChanged(nameof(ParameterIndex));
        OnPropertyChanged(nameof(ParameterKind));
        OnPropertyChanged(nameof(BlendMode));
        OnPropertyChanged(nameof(ChildIndex));
        OnPropertyChanged(nameof(AxisX));
        OnPropertyChanged(nameof(AxisY));
        OnPropertyChanged(nameof(DirectAxis));
        OnPropertyChanged(nameof(ChildMotion));
    }

    private void RefreshLayers(bool selectionOnly = false)
    {
        if (Draft.Controller is not { } animator)
        {
            return;
        }
        layerIndex = Math.Clamp(layerIndex, 0, animator.Layers.Length - 1);
        var layer = Layer!;
        stateIndex = Math.Clamp(stateIndex, 0, layer.States.Length - 1);
        transitionIndex = Math.Clamp(transitionIndex, 0, Math.Max(0, layer.Transitions.Length - 1));
        NormalizeNavigation();
        var missing = IsAction && !CanEditAction ? State?.AnimationId : null;
        // Only a missing motion changes the choices when the selection moves inside the same machine.
        if (selectionOnly && ReferenceEquals(listedLayer, RootLayer) && listedStates == layer.States &&
            listLanguage == UiLanguage.Current && listedMissingAction == missing)
        {
            return;
        }
        listedLayer = RootLayer;
        listedStates = layer.States;
        listLanguage = UiLanguage.Current;
        listedMissingAction = missing;
        static T[] Stable<T>(T[] previous, T[] next) => previous.SequenceEqual(next) ? previous : next;
        Modes = Stable(Modes, [UiLanguage.Get("Animator.Timed"), UiLanguage.Get("Animator.Conditional")]);
        LayerRows = Stable(LayerRows, animator.Layers.Select(l => new RigListEntry("Layers", l.Name,
            l.Muted ? UiLanguage.Get("RigAnimator.Muted") : l.Weight.ToString("P0"))).ToArray());
        StateRows = Stable(StateRows, layer.States.Select(s => new RigListEntry(
            s.SubMachine is not null ? "Group" : s.BlendTree is not null ? "RigAnimator" : "RigAnimation", s.Name,
            s.Id == layer.InitialState ? UiLanguage.Get("RigAnimator.Entry") : "")).ToArray());
        StateNames = Stable(StateNames, layer.States.Select((s, i) => $"{i + 1}  {s.Name}").ToArray());
        ToNames = Stable(ToNames, [.. StateNames, UiLanguage.Get("Animator.Exit")]);
        FromNames = Stable(FromNames, [UiLanguage.Get("RigAnimator.Any"), .. StateNames]);
        var motions = available.Select(r => r.Path).ToList();
        if (missing is { } id)
        {
            var name = document.Resources.FirstOrDefault(r => r.Id == id)?.Name ?? id.ToString();
            motions.Add($"{UiLanguage.Get("Missing")} · {name}");
        }
        MotionNames = Stable(MotionNames, [.. motions]);
        MaskNames = Stable(MaskNames, [UiLanguage.Get("Animator.None"), .. masks.Select(r => r.Name)]);
        var names = layer.States.ToDictionary(s => s.Id, s => s.Name);
        var timed = layer.Mode == RigLayerMode.Timed;
        string Name(Guid id) => id == Guid.Empty ? FromNames[0] : names.GetValueOrDefault(id, "?");
        string Time(RigTransition t) => timed ? $"{t.At:0.###} s  ·  " : "";
        TransitionNames = Stable(TransitionNames, layer.Transitions.Select((t, i) =>
            $"{i + 1}  ·  {Time(t)}{Name(t.From)} → {(t.To == Guid.Empty ? UiLanguage.Get("Animator.Exit") : Name(t.To))}").ToArray());
        // Avalonia clears each selection when its item source changes. Refresh sources before indices.
        EventRows = Stable(EventRows, layer.Transitions.Select(t => new RigListEntry("Transition",
            $"{Name(t.From)} → {(t.To == Guid.Empty ? UiLanguage.Get("Animator.Exit") : Name(t.To))}",
            timed ? $"{t.At:0.###} s" : string.Join(" ∧ ", t.Conditions.Select(c =>
                Parameters.FirstOrDefault(p => p.Id == c.ParameterId)?.Name)))).ToArray());
        OnPropertyChanged(nameof(LayerRows));
        OnPropertyChanged(nameof(StateRows));
        OnPropertyChanged(nameof(EventRows));
        OnPropertyChanged(nameof(StateNames));
        OnPropertyChanged(nameof(ToNames));
        OnPropertyChanged(nameof(FromNames));
        OnPropertyChanged(nameof(MotionNames));
        OnPropertyChanged(nameof(MaskNames));
        OnPropertyChanged(nameof(TransitionNames));
    }
}
