using Avalonia.Controls;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rigs;

internal sealed partial class RigEditorViewModel
{
    private readonly HashSet<Guid> selectedBones = [];
    private readonly HashSet<Guid> selectedLayers = [];
    private readonly HashSet<Guid> concealed = [];
    private readonly HashSet<Guid> collapsed = [];
    private readonly HashSet<Guid> protectedItems = [];

    public RigEditorNode[] Bones { get; private set; } = [];
    public RigEditorNode[] LayerTree { get; private set; } = [];
    public IReadOnlySet<Guid> SelectedBones => selectedBones;
    public IReadOnlySet<Guid> SelectedLayers => selectedLayers;
    public IReadOnlySet<Guid> Concealed => concealed;
    public IReadOnlySet<Guid> Collapsed => collapsed;
    public IReadOnlySet<Guid> ProtectedItems => protectedItems;
    public IReadOnlySet<Guid> WeightLocks => locked;
    public bool BoneEditable => !protectedItems.Contains(Bone.Id);
    public bool LayerEditable => Slot is { } slot && !protectedItems.Contains(slot.Id);
    public bool CanRemoveBone => BoneEditable && !TestMode && Draft.Bones.Length > 1;
    public bool CanRemoveLayer => LayerEditable && !TestMode;
    public bool CanEditWeights => LayerEditable && BoneEditable && !Locked;
    public bool RefreshingTree => refreshing;
    public bool BoneMode => Mode == 0;
    public int TransformTool { get; set => SetProperty(ref field, value); }
    public GridLength TreeWidth { get; set => SetProperty(ref field, value); } = new(1.2, GridUnitType.Star);
    public GridLength InspectorWidth { get; set => SetProperty(ref field, value); } = new(1.5, GridUnitType.Star);

    public string TreeFilter
    {
        get;
        set
        {
            if (SetProperty(ref field, value ?? ""))
            {
                RefreshTree();
            }
        }
    } = "";

    public bool BoneIsolated
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                Redraw?.Invoke();
            }
        }
    }

    public bool ShowBone(Guid id) => !concealed.Contains(id) && (!BoneIsolated || selectedBones.Contains(id));
    public bool ShowLayer(Guid id) => !concealed.Contains(id) && (!Isolate || selectedLayers.Contains(id));

    public RigFrame VisibleFrame(RigFrame frame)
    {
        if (concealed.Count == 0 && !Isolate)
        {
            return frame;
        }
        var values = new Dictionary<string, PropertyValue>(frame.Values);
        foreach (var layer in Draft.Slots)
        {
            if (!ShowLayer(layer.Id))
            {
                values[RigChannels.Opacity(layer.Id)] = 0;
            }
        }
        return frame with { Values = values };
    }

    public void RestoreTree(RigEditorState state)
    {
        void Restore(HashSet<Guid> ids, Guid[]? source, IEnumerable<Guid> valid)
        {
            ids.Clear();
            ids.UnionWith(source ?? []);
            ids.IntersectWith(valid);
        }
        var bones = Draft.Bones.Select(b => b.Id);
        var layers = Draft.Slots.Select(s => s.Id);
        Restore(selectedBones, state.SelectedBones, bones);
        Restore(selectedLayers, state.SelectedLayers, layers);
        Restore(concealed, state.Concealed, bones.Concat(layers));
        Restore(collapsed, state.Collapsed, bones);
        Restore(protectedItems, state.ProtectedItems, bones.Concat(layers));
        Restore(locked, state.WeightLocks, bones);
        BoneIsolated = state.BoneIsolated;
        TransformTool = Math.Clamp(state.TransformTool, 0, 3);
        if (state.TreeWidth > 0 && state.InspectorWidth > 0)
        {
            TreeWidth = new(state.TreeWidth, GridUnitType.Star);
            InspectorWidth = new(state.InspectorWidth, GridUnitType.Star);
        }
        Update();
    }

    private void RefreshBoneSelection()
    {
        var before = collapsed.Count;
        if (before > 0)
        {
            collapsed.ExceptWith(Ancestors(Bone));
        }
        if (dragging is not null || !ReferenceEquals(Binding?.Asset, Draft) || Frame is not { } frame || before != collapsed.Count)
        {
            Update();
            return;
        }
        // Selecting another bone does not change the evaluated pose, image list or hierarchy.
        refreshing = true;
        try
        {
            Keep(selectedBones, Bone.Id, Draft.Bones.Select(b => b.Id));
            Status = frame.Unreachable.Length > 0 ? UiLanguage.Get("Rig.Unreachable") : "";
            OnPropertyChanged(string.Empty);
            OnPropertyChanged(nameof(SelectedParent));
        }
        finally
        {
            refreshing = false;
        }
        Redraw?.Invoke();
    }

    private static void Keep(HashSet<Guid> selection, Guid? primary, IEnumerable<Guid> available)
    {
        selection.IntersectWith(available);
        if (primary is { } id && !selection.Contains(id))
        {
            selection.Clear();
            selection.Add(id);
        }
    }

    private void RefreshTree()
    {
        var previous = refreshing;
        refreshing = true;
        try
        {
            Keep(selectedBones, Bone.Id, Draft.Bones.Select(b => b.Id));
            Keep(selectedLayers, Slot?.Id, Draft.Slots.Select(s => s.Id));

            var text = TreeFilter.Trim();
            bool Match(string name) => name.Contains(text, StringComparison.CurrentCultureIgnoreCase);
            var required = text.Length == 0 ? null : Draft.Bones.Where(b => Match(b.Name))
                .SelectMany(b => Ancestors(b).Append(b.Id)).ToHashSet();
            var children = Draft.Bones.ToLookup(b => b.ParentId);
            List<RigEditorNode> nodes = [];
            Stack<(RigBone Bone, int Depth)> stack = new(children[null].Reverse().Select(b => (b, 0)));
            while (stack.TryPop(out var item))
            {
                var (bone, depth) = item;
                if (required is not null && !required.Contains(bone.Id))
                {
                    continue;
                }
                var expanded = required is not null || !collapsed.Contains(bone.Id);
                nodes.Add(new(bone.Id, bone.Name, false, depth, children.Contains(bone.Id), expanded,
                    !concealed.Contains(bone.Id), protectedItems.Contains(bone.Id)));
                if (expanded)
                {
                    foreach (var child in children[bone.Id].Reverse())
                    {
                        stack.Push((child, depth + 1));
                    }
                }
            }
            var layers = Draft.Slots.Where(s => Match(s.Name)).Select(s => new RigEditorNode(
                s.Id, s.Name, true, 0, false, false, !concealed.Contains(s.Id), protectedItems.Contains(s.Id))).ToArray();
            if (!nodes.SequenceEqual(Bones))
            {
                Bones = [.. nodes];
                OnPropertyChanged(nameof(Bones));
            }
            if (!layers.SequenceEqual(LayerTree))
            {
                LayerTree = layers;
                OnPropertyChanged(nameof(LayerTree));
            }
        }
        finally
        {
            refreshing = previous;
        }
        if (!previous)
        {
            Redraw?.Invoke();
        }
    }

    public void SelectNodes(bool layer, Guid[] ids)
    {
        if (ids.Length == 0 || refreshing)
        {
            return;
        }
        var selected = layer ? selectedLayers : selectedBones;
        selected.Clear();
        selected.UnionWith(ids);
        var previous = (BoneIndex, SlotIndex);
        if (layer)
        {
            SlotIndex = Array.FindIndex(Draft.Slots, s => s.Id == ids[0]);
        }
        else
        {
            BoneIndex = Array.FindIndex(Draft.Bones, b => b.Id == ids[0]);
        }
        if (previous == (BoneIndex, SlotIndex))
        {
            Redraw?.Invoke();
        }
    }

    public void ToggleNode(RigEditorNode node, string action)
    {
        var target = action switch
        {
            "expand" => collapsed,
            "lock" => protectedItems,
            _ => concealed
        };
        var ids = node.Layer ? selectedLayers : selectedBones;
        var items = action == "expand" || !ids.Contains(node.Id) ? [node.Id] : ids;
        if (target.Contains(node.Id))
        {
            target.ExceptWith(items);
        }
        else
        {
            target.UnionWith(items);
        }
        RefreshTree();
        OnPropertyChanged(nameof(BoneEditable));
        OnPropertyChanged(nameof(LayerEditable));
        OnPropertyChanged(nameof(CanEditWeights));
        OnPropertyChanged(nameof(CanRemoveBone));
        OnPropertyChanged(nameof(CanRemoveLayer));
        OnPropertyChanged(nameof(CanAddIk));
    }

    public void ReorderNodes(bool layer, int from, int to)
    {
        var nodes = layer ? LayerTree : Bones;
        if (TestMode || (uint)from >= nodes.Length || (uint)to >= nodes.Length || from == to)
        {
            return;
        }
        var selected = layer ? selectedLayers : selectedBones;
        var moving = selected.Contains(nodes[from].Id) ? selected : [nodes[from].Id];
        if (moving.Contains(nodes[to].Id) || moving.Overlaps(protectedItems))
        {
            return;
        }
        var anchor = nodes[to].Id;
        T[] Reorder<T>(T[] list, Func<T, Guid> getId)
        {
            var result = list.Where(v => !moving.Contains(getId(v))).ToList();
            var position = result.FindIndex(v => getId(v) == anchor) + (to > from ? 1 : 0);
            result.InsertRange(position, list.Where(v => moving.Contains(getId(v))));
            return [.. result];
        }
        if (layer)
        {
            var primary = Slot?.Id;
            var slots = Reorder(Draft.Slots, s => s.Id);
            slotIndex = Array.FindIndex(slots, s => s.Id == primary);
            Edit(Draft with { Slots = slots });
        }
        else
        {
            var parent = Draft.Bones.First(b => b.Id == nodes[from].Id).ParentId;
            if (Draft.Bones.Any(b => moving.Contains(b.Id) && b.ParentId != parent))
            {
                Status = UiLanguage.Get("RigEditor.Siblings");
                return;
            }
            var target = Draft.Bones.First(b => b.Id == anchor);
            while (target.ParentId != parent && target.ParentId is { } id)
            {
                target = Draft.Bones.First(b => b.Id == id);
            }
            if (target.ParentId != parent || moving.Contains(target.Id))
            {
                Status = UiLanguage.Get("RigEditor.Siblings");
                return;
            }
            anchor = target.Id;
            var primary = Bone.Id;
            var bones = Reorder(Draft.Bones, b => b.Id);
            boneIndex = Array.FindIndex(bones, b => b.Id == primary);
            Edit(Draft with { Bones = bones });
        }
    }
}
