using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rigs;

internal sealed partial class RigAnimatorViewModel
{
    private Guid[] machinePath = [];
    private RigAnimationLayer? cachedRoot;
    private Guid[]? cachedPath;
    private RigAnimationLayer? cachedMachine;
    private RigState[] copiedNodes = [];
    private RigTransition[] copiedEdges = [];
    private RigInspectorTarget inspectorTarget;

    public Guid[] MachinePath => machinePath;
    public double GraphZoom { get; set; } = 1;
    public double GraphX { get; set; } = 20;
    public double GraphY { get; set; } = 20;
    public double SidebarWidth { get; set; } = 198;
    public double InspectorWidth { get; set; } = 282;
    public bool SnapNodes { get; set; } = true;
    public bool InMachine => machinePath.Length > 0;
    public bool IsLayer => inspectorTarget == RigInspectorTarget.Layer;
    public bool IsEdge => inspectorTarget == RigInspectorTarget.Transition && HasTransition;
    public bool IsState => inspectorTarget == RigInspectorTarget.State;
    public bool EditingBlend => inspectorTarget == RigInspectorTarget.Blend && HasBlend;
    public int SelectedNodeIndex => IsState || EditingBlend ? StateIndex : -1;
    public int SelectedEdgeIndex => IsEdge ? TransitionIndex : -1;
    public bool CanDeleteNode => IsState && CanRemoveState;
    public string StateTitle => StateName.StartsWith(StateType + " ", StringComparison.Ordinal) || StateName == StateType
        ? StateName : $"{StateType}  ·  {StateName}";
    public string TransitionTitle => $"{UiLanguage.Get("RigAnimator.Transition")}  ·  {EventRows.ElementAtOrDefault(transitionIndex)?.Title}";
    internal (RigInspectorTarget Target, Guid? Id, int Child) SelectionKey =>
        (inspectorTarget, IsLayer ? RootLayer?.Id : IsEdge ? Transition?.Id : State?.Id, EditingBlend ? ChildIndex : -1);
    public string StateType => UiLanguage.Get(IsMachine ? "Animator.Machine" :
        HasBlend ? "Animator.Blend" : "RigAnimator.State");
    public bool IsMachine => State?.SubMachine is not null;
    public bool IsAction => State is { SubMachine: null, BlendTree: null };
    public bool IsTimed => Layer?.Mode == RigLayerMode.Timed;
    public bool IsConditional => Layer?.Mode == RigLayerMode.Conditional;
    public bool CanPaste => copiedNodes.Length != 0;
    public string Breadcrumb => string.Join("  ›  ", new[] { LayerName }.Concat(Ancestors().Select(s => s.Name)));
    public RigLayerStatus? Live => Frame?.Layers.FirstOrDefault(l => l.LayerId == RootLayer?.Id);
    public string Monitor => Live is { } live ? UiLanguage.Format("Animator.Monitor", live.NormalizedTime, live.TransitionWeight) + "   " +
        string.Join("  ", live.MotionWeights.Where(k => k.Value > 0).Select(k =>
            $"{MotionName(k.Key)} {k.Value:P0}")) : "";

    public string[] Modes { get; private set; } = [];

    private int[] MatchingEvents => Layer is { } layer && Transition is { } current ? layer.Transitions
        .Select((t, i) => (t, i)).Where(pair => pair.t.From == current.From && pair.t.To == current.To)
        .Select(pair => pair.i).ToArray() : [];

    public bool HasRepeats => IsTimed && MatchingEvents.Length > 1;
    public string[] RepeatedNames => MatchingEvents.Select(i => TransitionNames[i]).ToArray();
    public int RepeatedIndex
    {
        get => Array.IndexOf(MatchingEvents, transitionIndex);
        set
        {
            if (!refreshing && value != RepeatedIndex && (uint)value < MatchingEvents.Length)
            {
                SelectEdge(MatchingEvents[value]);
                PreviewTime = At;
            }
        }
    }

    public int LayerMode
    {
        get => (int)(Layer?.Mode ?? 0);
        set
        {
            if (Layer is { } layer && value is 0 or 1 && value != LayerMode)
            {
                SetLayer(layer with { Mode = (RigLayerMode)value });
            }
        }
    }

    public RigAnimationLayer? Layer
    {
        get
        {
            var root = RootLayer;
            if (root is null || machinePath.Length == 0)
            {
                return root;
            }
            // Position, hit testing and bindings all read this view of the same immutable machine.
            if (ReferenceEquals(root, cachedRoot) && cachedPath == machinePath)
            {
                return cachedMachine;
            }
            if (Ancestors().LastOrDefault()?.SubMachine is not { } machine)
            {
                return root;
            }
            cachedRoot = root;
            cachedPath = machinePath;
            return cachedMachine = root with
            {
                InitialState = machine.InitialState, States = machine.States, Transitions = machine.Transitions,
                EntryPosition = machine.EntryPosition, AnyPosition = machine.AnyPosition, ExitPosition = machine.ExitPosition
            };
        }
    }

    private IEnumerable<RigState> Ancestors()
    {
        var states = RootLayer?.States ?? [];
        foreach (var id in machinePath)
        {
            if (states.FirstOrDefault(s => s.Id == id) is not { SubMachine: { } inner } node)
            {
                yield break;
            }
            yield return node;
            states = inner.States;
        }
    }

    private RigAnimationLayer WriteMachine(RigAnimationLayer next)
    {
        if (!InMachine)
        {
            return next;
        }
        RigState[] Replace(RigState[] states, int depth) => states.Select(node =>
        {
            if (node.Id != machinePath[depth] || node.SubMachine is not { } sub)
            {
                return node;
            }
            var inner = depth + 1 < machinePath.Length
                ? sub with { States = Replace(sub.States, depth + 1) }
                : new RigStateMachine(next.InitialState, next.States, next.Transitions)
                {
                    EntryPosition = next.EntryPosition, AnyPosition = next.AnyPosition, ExitPosition = next.ExitPosition
                };
            return node with { SubMachine = inner };
        }).ToArray();
        var root = RootLayer!;
        return root with
        {
            States = Replace(root.States, 0), Weight = next.Weight, Name = next.Name, Mode = next.Mode,
            Muted = next.Muted, MaskId = next.MaskId, Additive = next.Additive
        };
    }

    private void NormalizeNavigation()
    {
        if (machinePath.Length != 0)
        {
            var valid = Ancestors().Count();
            if (valid < machinePath.Length)
            {
                machinePath = machinePath[..valid];
            }
        }
        if (machinePath.Length == 0)
        {
            cachedRoot = cachedMachine = null;
            cachedPath = null;
        }
        NormalizeBlend();
        if (inspectorTarget == RigInspectorTarget.Blend && !HasBlend ||
            inspectorTarget == RigInspectorTarget.Transition && !HasTransition)
        {
            InspectState();
        }
    }

    public void SelectLayer()
    {
        if (refreshing || IsLayer)
        {
            return;
        }
        InspectLayer();
        RefreshSelection();
    }

    private void InspectLayer()
    {
        InspectState();
        inspectorTarget = RigInspectorTarget.Layer;
    }

    private void InspectState()
    {
        inspectorTarget = RigInspectorTarget.State;
        blendPath = [];
        blendIndex = 0;
    }

    private void InspectEdge()
    {
        InspectState();
        inspectorTarget = RigInspectorTarget.Transition;
        conditionIndex = 0;
    }

    private void NavigateRoot()
    {
        machinePath = [];
        InspectLayer();
    }

    public void Navigate(Guid[] path)
    {
        machinePath = path;
        InspectLayer();
        stateIndex = transitionIndex = 0;
        GraphX = GraphY = 20;
        GraphZoom = 1;
        RefreshSelection();
    }

    [RelayCommand]
    public void OpenNode()
    {
        if (State?.SubMachine is not null)
        {
            Navigate([.. machinePath, State.Id]);
        }
        else if (IsAction)
        {
            EditAction();
        }
        else if (State?.BlendTree is not null)
        {
            InspectState();
            inspectorTarget = RigInspectorTarget.Blend;
            ShowSamples = false;
            RefreshSelection();
        }
    }

    [RelayCommand]
    public void ParentMachine()
    {
        if (InMachine)
        {
            var child = machinePath[^1];
            Navigate(machinePath[..^1]);
            SelectNode(Array.FindIndex(Layer!.States, s => s.Id == child));
        }
    }

    public void SelectNode(int index)
    {
        if (!refreshing && (uint)index < Layer?.States.Length && (!IsState || stateIndex != index))
        {
            stateIndex = index;
            InspectState();
            RefreshSelection();
        }
    }

    public void SelectEdge(int index)
    {
        if (!refreshing && (uint)index < Layer?.Transitions.Length && (!IsEdge || transitionIndex != index))
        {
            transitionIndex = index;
            InspectEdge();
            RefreshSelection();
        }
    }

    public void ReorderLayer(int from, int to)
    {
        LayerIndex = from;
        Move(to - from);
    }

    public void ReorderEdge(int from, int to)
    {
        if (IsConditional && Layer is { } layer)
        {
            var edges = layer.Transitions.ToList();
            var edge = edges[from];
            edges.RemoveAt(from);
            edges.Insert(to, edge);
            transitionIndex = to;
            InspectEdge();
            SetLayer(layer with { Transitions = [.. edges] });
        }
    }

    public void Connect(Guid from, Guid to)
    {
        if (Layer is not { } layer)
        {
            return;
        }
        var edge = new RigTransition(from, to, IsTimed ? PreviewTime : 0)
        {
            Id = Guid.NewGuid(), ExitTime = IsConditional ? 1 : null, CanTransitionToSelf = from == to
        };
        var edges = layer.Transitions.Append(edge);
        var ordered = IsTimed ? edges.OrderBy(e => e.At).ToArray() : edges.ToArray();
        transitionIndex = Array.IndexOf(ordered, edge);
        InspectEdge();
        SetLayer(layer with { Transitions = ordered });
    }

    public bool AcceptsAction(Guid id) => available.Any(r => r.Id == id);

    public bool CanDropMotion(Guid id, int index) => AcceptsAction(id) && Layer is { } layer &&
        (index == -1 || layer.States.ElementAtOrDefault(index) is { SubMachine: null, BlendTree: null });

    public void DropMotion(Guid id, int index)
    {
        if (!CanDropMotion(id, index))
        {
            return;
        }
        if (index < 0)
        {
            DropAction(id, new(200 + Layer!.States.Length / 4 * 220, Layer.States.Length % 4 * 100));
        }
        else
        {
            SelectNode(index);
            MotionIndex = Array.FindIndex(available, a => a.Id == id);
        }
    }

    public void DropAction(Guid id, Vector2 position)
    {
        if (Layer is { } layer && available.FirstOrDefault(a => a.Id == id) is { } asset)
        {
            InspectState();
            stateIndex = layer.States.Length;
            var added = new RigState(Guid.NewGuid(), Path.GetFileNameWithoutExtension(asset.Name), id) { Position = position };
            SetLayer(layer with { States = [.. layer.States, added] });
        }
    }

    public static Vector2 NodePosition(RigAnimationLayer layer, int index) => index switch
    {
        -1 => layer.EntryPosition ?? new(0, 0),
        -2 => layer.AnyPosition ?? new(0, 100),
        -3 => layer.ExitPosition ?? new(0, 200),
        _ => layer.States[index].Position ?? new(200 + index / 4 * 220, index % 4 * 100)
    };

    public void MoveNodes(IReadOnlyDictionary<int, Vector2> positions)
    {
        if (Layer is { } layer && positions.Count != 0)
        {
            Vector2? Get(int i, Vector2? fallback) => positions.TryGetValue(i, out var p) ? p : fallback;
            SetLayer(layer with
            {
                EntryPosition = Get(-1, layer.EntryPosition), AnyPosition = Get(-2, layer.AnyPosition),
                ExitPosition = Get(-3, layer.ExitPosition),
                States = layer.States.Select((s, i) => s with { Position = Get(i, s.Position) }).ToArray()
            });
        }
    }

    public void CopyNodes(IReadOnlyCollection<Guid> ids)
    {
        if (Layer is { } layer)
        {
            copiedNodes = layer.States.Where(s => ids.Contains(s.Id)).ToArray();
            copiedEdges = layer.Transitions.Where(t => ids.Contains(t.From) && ids.Contains(t.To)).ToArray();
        }
    }

    public void PasteNodes()
    {
        if (Layer is not { } layer || !CanPaste)
        {
            return;
        }
        var map = RigResources.States(copiedNodes).ToDictionary(s => s.Id, _ => Guid.NewGuid());
        Guid Remap(Guid id) => map.GetValueOrDefault(id, id);
        RigTransition CopyEdge(RigTransition edge) => edge with
        {
            Id = Guid.NewGuid(), From = Remap(edge.From), To = Remap(edge.To),
            SourceStateId = edge.SourceStateId is { } from ? Remap(from) : null,
            DestinationStateId = edge.DestinationStateId is { } to ? Remap(to) : null
        };
        RigState CopyNode(RigState node) => node with
        {
            Id = Remap(node.Id),
            SubMachine = node.SubMachine is not { } sub ? null : sub with
            {
                InitialState = Remap(sub.InitialState), States = sub.States.Select(CopyNode).ToArray(),
                Transitions = sub.Transitions.Select(CopyEdge).ToArray()
            }
        };
        var nodes = copiedNodes.Select((s, i) => CopyNode(s) with
        {
            Position = (s.Position ?? new Vector2(200, i * 100)) + new Vector2(40, 60)
        }).ToArray();
        stateIndex = layer.States.Length;
        InspectState();
        // Absolute events at the same instant cannot be duplicated in a single timed machine.
        SetLayer(layer with
        {
            States = [.. layer.States, .. nodes],
            Transitions = IsTimed ? layer.Transitions : [.. layer.Transitions, .. copiedEdges.Select(CopyEdge)]
        });
    }

    public void RemoveNodes(IReadOnlyCollection<Guid> ids)
    {
        if (Layer is not { } layer || !layer.States.Any(s => ids.Contains(s.Id)))
        {
            return;
        }
        var states = layer.States.Where(s => !ids.Contains(s.Id)).ToArray();
        if (states.Length == 0)
        {
            return;
        }
        var removed = RigResources.States(layer.States.Where(s => ids.Contains(s.Id))).Select(s => s.Id).ToHashSet();
        RigTransition[] Filter(RigTransition[] edges) => edges.Where(t =>
            !removed.Contains(t.From) && !removed.Contains(t.To) &&
            !removed.Contains(t.SourceStateId ?? Guid.Empty) && !removed.Contains(t.DestinationStateId ?? Guid.Empty)).ToArray();
        RigState[] Clean(RigState[] nodes) => nodes.Select(s => s.SubMachine is { } m
            ? s with { SubMachine = m with { Transitions = Filter(m.Transitions), States = Clean(m.States) } } : s).ToArray();
        var root = WriteMachine(layer with
        {
            States = states, InitialState = ids.Contains(layer.InitialState) ? states[0].Id : layer.InitialState
        });
        var layers = Draft.Controller!.Layers.ToArray();
        layers[layerIndex] = root with { States = Clean(root.States), Transitions = Filter(root.Transitions) };
        InspectState();
        Edit(Draft with { Controller = Draft.Controller with { Layers = layers } });
    }

    public void GroupNodes(IReadOnlyCollection<Guid> ids)
    {
        if (Layer is not { } layer || layer.States.Where(s => ids.Contains(s.Id)).ToArray() is not { Length: > 0 } nodes)
        {
            return;
        }
        var group = Guid.NewGuid();
        bool Inside(RigTransition t) => ids.Contains(t.From) && ids.Contains(t.To);
        var entry = ids.Contains(layer.InitialState) ? layer.InitialState : nodes[0].Id;
        var machine = new RigStateMachine(entry, nodes, layer.Transitions.Where(Inside).ToArray());
        var parent = new RigState(group, UiLanguage.Get("Animator.Machine"), Guid.Empty)
        {
            SubMachine = machine, Position = nodes[0].Position
        };
        var edges = layer.Transitions.Where(t => !Inside(t)).Select(t =>
            ids.Contains(t.From) ? t with { From = group, SourceStateId = t.SourceStateId ?? t.From } :
            ids.Contains(t.To) ? t with { To = group, DestinationStateId = t.DestinationStateId ?? t.To } : t).ToArray();
        var remaining = layer.States.Where(s => !ids.Contains(s.Id)).ToArray();
        stateIndex = remaining.Length;
        InspectState();
        SetLayer(layer with
        {
            States = [.. remaining, parent], InitialState = ids.Contains(layer.InitialState) ? group : layer.InitialState,
            Transitions = edges
        });
    }

    [RelayCommand]
    public void Ungroup()
    {
        if (Layer is not { } layer || State is not { SubMachine: { } sub } node)
        {
            return;
        }
        RigTransition Expand(RigTransition edge)
        {
            if (edge.From == node.Id)
            {
                var target = sub.States.FirstOrDefault(s => s.Id == edge.SourceStateId ||
                    s.SubMachine is { } m && RigResources.States(m.States).Any(x => x.Id == edge.SourceStateId))?.Id ?? sub.InitialState;
                edge = edge with { From = target, SourceStateId = target == edge.SourceStateId ? null : edge.SourceStateId };
            }
            if (edge.To == node.Id)
            {
                var target = sub.States.FirstOrDefault(s => s.Id == edge.DestinationStateId ||
                    s.SubMachine is { } m && RigResources.States(m.States).Any(x => x.Id == edge.DestinationStateId))?.Id ?? sub.InitialState;
                edge = edge with { To = target, DestinationStateId = target == edge.DestinationStateId ? null : edge.DestinationStateId };
            }
            return edge;
        }
        var transitions = layer.Transitions.Select(Expand).Concat(sub.Transitions);
        SetLayer(layer with
        {
            InitialState = layer.InitialState == node.Id ? sub.InitialState : layer.InitialState,
            States = [.. layer.States.Where(s => s.Id != node.Id), .. sub.States],
            Transitions = IsTimed ? transitions.OrderBy(t => t.At).ToArray() : transitions.ToArray()
        });
    }
}
