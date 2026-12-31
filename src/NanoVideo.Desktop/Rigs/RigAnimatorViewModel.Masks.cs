using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rigs;

internal sealed partial class RigAnimatorViewModel
{
    private readonly Dictionary<Guid, (RigMask Initial, string Source)> maskSources = [];
    private ProjectResource[] masks = [];
    private int maskRow;
    private (Guid Id, string? Channel, string Name)[] rows = [];
    private Dictionary<string, double> resolved = [];
    private RigAsset? maskAsset;
    private RigMask? displayedMask;
    private string? maskLanguage;
    private string[]? maskLabels;

    internal Func<RigMask, ProjectResource>? CreateMask { get; set; }
    internal Action<ProjectResource[]>? SaveTogether { get; set; }
    public bool HasMask => Mask is not null;
    public bool ShowMask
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

    // The draft's filtered resource lists can change while an editor remains open.
    internal IReadOnlyList<ProjectResource> ReferenceChoices(bool mask) => mask ? masks : available;

    public string[] MaskNames { get; private set; } = [];
    public string[] MaskRows => maskLabels ??= rows.Select(r => $"{WeightOf(r):P0}  {r.Name}").ToArray();
    public RigMask? Mask => Layer?.MaskId is { } id ? Draft.Masks.GetValueOrDefault(id) ??
        maskSources.GetValueOrDefault(id).Initial : null;
    public int MaskIndex
    {
        get
        {
            if (Layer?.MaskId is not { } id)
            {
                return 0;
            }
            var index = Array.FindIndex(masks, r => r.Id == id);
            return index < 0 ? -1 : index + 1;
        }
        set
        {
            if (!refreshing && Layer is { } layer && value != MaskIndex && (uint)value <= masks.Length)
            {
                SetLayer(layer with { MaskId = value == 0 ? null : masks[value - 1].Id });
            }
        }
    }

    public bool CanDropMask(Guid id, int index) => (uint)index < Draft.Controller?.Layers.Length &&
        masks.Any(mask => mask.Id == id);

    public void DropMask(Guid id, int index)
    {
        if (CanDropMask(id, index))
        {
            LayerIndex = index;
            MaskIndex = Array.FindIndex(masks, mask => mask.Id == id) + 1;
        }
    }

    public int MaskRow
    {
        get => rows.Length == 0 ? -1 : maskRow;
        set
        {
            if (!refreshing && (uint)value < rows.Length && maskRow != value)
            {
                maskRow = value;
                OnPropertyChanged(nameof(MaskRow));
                OnPropertyChanged(nameof(MaskWeight));
                Redraw?.Invoke();
            }
        }
    }

    public Guid HighlightedBone => rows.ElementAtOrDefault(maskRow).Id;
    public double BoneWeight(Guid id) => resolved.GetValueOrDefault(RigChannels.Rotation(id));

    private double WeightOf((Guid Id, string? Channel, string Name) row)
    {
        if (row.Channel is { } key)
        {
            return resolved.GetValueOrDefault(key);
        }
        return resolved.GetValueOrDefault(RigChannels.Rotation(row.Id),
            resolved.GetValueOrDefault(RigChannels.Opacity(row.Id), resolved.GetValueOrDefault(RigChannels.Weight(row.Id))));
    }

    public double MaskWeight
    {
        get => WeightOf(rows.ElementAtOrDefault(maskRow));
        set
        {
            if (refreshing || Mask is not { } mask || Binding?.Asset is not { } asset || MaskRow < 0 ||
                value == MaskWeight || value is < 0 or > 1)
            {
                return;
            }
            var (id, key, _) = rows[maskRow];
            var next = mask with
            {
                Bones = new(mask.Bones), Slots = new(mask.Slots), Constraints = new(mask.Constraints),
                Channels = new(mask.Channels)
            };
            if (key is not null)
            {
                next.Channels[key] = value;
            }
            else
            {
                void Branch(Guid target)
                {
                    foreach (var channel in next.Channels.Keys.Where(c => RigChannels.Id(c) == target).ToArray())
                    {
                        next.Channels.Remove(channel);
                    }
                    foreach (var child in asset.Bones.Where(b => b.ParentId == target))
                    {
                        next.Bones.Remove(child.Id);
                        Branch(child.Id);
                    }
                }
                Branch(id);
                var weights = asset.Bones.Any(b => b.Id == id) ? next.Bones :
                    asset.Slots.Any(s => s.Id == id) ? next.Slots : next.Constraints;
                weights[id] = value;
            }
            SetMask(next);
        }
    }

    private void SetMask(RigMask next) =>
        Edit(Draft with { Masks = new(Draft.Masks) { [next.Id] = next } });

    private void LoadMasks()
    {
        if (!IsController)
        {
            return;
        }
        List<ProjectResource> choices = [];
        foreach (var r in document.Resources.Where(r => !r.Missing && RigResources.IsMask(r)))
        {
            RigMask mask;
            try
            {
                mask = RigResources.Read<RigMask>(r);
            }
            catch (InvalidDataException)
            {
                continue;
            }
            if (mask.RigId == Draft.RigId)
            {
                choices.Add(r);
                if (!maskSources.TryGetValue(r.Id, out var old))
                {
                    maskSources[r.Id] = (mask, r.Source);
                }
                else if (r.Source != old.Source)
                {
                    // Keep the old revision while a local edit would overwrite another editor's changes.
                    if (Draft.Masks.GetValueOrDefault(r.Id) != baseline.Masks.GetValueOrDefault(r.Id))
                    {
                        continue;
                    }
                    ForgetMaskRevision(r.Id);
                    maskSources[r.Id] = (mask, r.Source);
                }
            }
        }
        masks = [.. choices];
    }

    private void ForgetMaskRevision(Guid id)
    {
        // Undoing an unrelated edit must not restore a stale shared mask.
        var revisions = new Dictionary<Dictionary<Guid, RigMask>, Dictionary<Guid, RigMask>>();
        RigMotionDraft Rebase(RigMotionDraft item)
        {
            if (!item.Masks.ContainsKey(id))
            {
                return item;
            }
            if (!revisions.TryGetValue(item.Masks, out var next))
            {
                next = new(item.Masks);
                next.Remove(id);
                revisions.Add(item.Masks, next);
            }
            return item with { Masks = next };
        }
        Draft = Rebase(Draft);
        baseline = Rebase(baseline);
        if (gesture is not null)
        {
            gesture = Rebase(gesture);
        }
        foreach (var history in new[] { undo, redo })
        {
            var items = history.Reverse().Select(Rebase).ToArray();
            history.Clear();
            foreach (var item in items)
            {
                history.Push(item);
            }
        }
    }

    private IEnumerable<ProjectResource> MaskChanges(ProjectDocument project)
    {
        foreach (var id in Draft.Masks.Keys.Union(baseline.Masks.Keys))
        {
            var original = maskSources[id];
            var mask = Draft.Masks.GetValueOrDefault(id, original.Initial);
            if (mask == baseline.Masks.GetValueOrDefault(id, original.Initial))
            {
                continue;
            }
            if (project.Resources.FirstOrDefault(r => r.Id == id && !r.Missing) is not { } current ||
                current.Source != original.Source)
            {
                throw new InvalidOperationException(UiLanguage.Get("RigAnimator.Conflict"));
            }
            yield return current with { Source = RigResources.Write(mask, current.Source) };
        }
    }

    private void RefreshMask()
    {
        var asset = Binding?.Asset;
        var mask = Mask;
        if (ReferenceEquals(maskAsset, asset) && ReferenceEquals(displayedMask, mask) && maskLanguage == UiLanguage.Current)
        {
            return;
        }
        maskLabels = null;
        if (asset is null || mask is null)
        {
            maskAsset = asset;
            displayedMask = mask;
            maskLanguage = UiLanguage.Current;
            rows = [];
            resolved = [];
            return;
        }
        resolved = RigMaskWeights.Resolve(mask, asset, null)!;
        var children = asset.Bones.ToLookup(b => b.ParentId);
        List<(Guid, string?, string)> items = [];
        var channelsById = resolved.Keys.ToLookup(RigChannels.Id);
        void Add(Guid id, string name, int depth)
        {
            var indent = new string(' ', depth * 3);
            items.Add((id, null, indent + name));
            foreach (var key in channelsById[id])
            {
                items.Add((id, key, indent + "   · " + UiLanguage.Get("Rig." + key[37..])));
            }
            foreach (var child in children[id])
            {
                Add(child.Id, child.Name, depth + 1);
            }
        }
        foreach (var bone in children[null])
        {
            Add(bone.Id, bone.Name, 0);
        }
        foreach (var slot in asset.Slots)
        {
            Add(slot.Id, slot.Name, 0);
        }
        foreach (var ik in asset.Constraints)
        {
            Add(ik.Id, "IK · " + ik.Name, 0);
        }
        maskAsset = asset;
        displayedMask = mask;
        maskLanguage = UiLanguage.Current;
        rows = [.. items];
        maskRow = Math.Clamp(maskRow, 0, Math.Max(0, rows.Length - 1));
    }

    [RelayCommand]
    public void NewMask() => CreateAndAssign(new(Guid.NewGuid(), Draft.RigId));

    [RelayCommand]
    public void CopyMask()
    {
        if (Mask is { } mask)
        {
            CreateAndAssign(mask);
        }
    }

    private void CreateAndAssign(RigMask mask)
    {
        if (Layer is not { } layer || CreateMask is null)
        {
            return;
        }
        try
        {
            var resource = CreateMask(mask);
            Refresh();
            SetLayer(layer with { MaskId = resource.Id });
            ShowMask = true;
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Status = error.Message;
            OnPropertyChanged(nameof(Status));
        }
    }

    [RelayCommand]
    public void AllBones() => Fill(1);

    [RelayCommand]
    public void NoBones() => Fill(0);

    private void Fill(double value)
    {
        if (Mask is { } mask)
        {
            SetMask(new(mask.Id, Draft.RigId) { DefaultWeight = value });
        }
    }

    [RelayCommand]
    public void InvertMask()
    {
        if (Mask is { } mask)
        {
            SetMask(mask with
            {
                DefaultWeight = 1 - mask.DefaultWeight,
                Bones = mask.Bones.ToDictionary(k => k.Key, k => 1 - k.Value),
                Slots = mask.Slots.ToDictionary(k => k.Key, k => 1 - k.Value),
                Constraints = mask.Constraints.ToDictionary(k => k.Key, k => 1 - k.Value),
                Channels = mask.Channels.ToDictionary(k => k.Key, k => 1 - k.Value)
            });
        }
    }
}
