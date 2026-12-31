using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using SkiaSharp;

namespace NanoVideo.Desktop.Rigs;

internal sealed partial class RigEditorViewModel : ObservableObject, IDisposable
{
    private readonly Stack<RigAsset> undo = [];
    private readonly Stack<RigAsset> redo = [];
    private readonly HashSet<Guid> locked = [];
    private readonly Func<RigAsset, Task<bool>> apply;
    private readonly Func<ProjectAsset[]> images;
    private readonly Func<Guid, SKImage> load;
    private readonly Action<Guid> editMotion;
    private readonly Dictionary<Guid, SKImage> textures = [];
    private RigAsset baseline;
    private RigAsset? dragging;
    private RigInstance test;
    private RigInstance? previousTest;
    private RigPose? previewPose;
    private RigAnimation? previewMotion;
    private ProjectResource? previewResource;
    private double previewTime;
    private int boneIndex;
    private int slotIndex;
    private int imageIndex;
    private int mode;
    private int vertex;
    private bool refreshing;

    public RigEditorViewModel(RigAsset asset, Func<ProjectAsset[]> images, Func<Guid, SKImage> load,
        Func<RigAsset, Task<bool>> apply, Action<Guid> editMotion)
    {
        Draft = baseline = asset;
        this.images = images;
        this.load = load;
        this.apply = apply;
        this.editMotion = editMotion;
        test = new(asset.Id);
        RefreshImages();
    }

    public RigAsset Draft { get; private set; }
    public RigBinding? Binding { get; private set; }
    public RigFrame? Frame { get; private set; }
    public IReadOnlyDictionary<Guid, SKImage> Textures => textures;
    public bool Dirty => Draft != baseline;
    public bool CanApply => Dirty && Binding is not null;
    public bool CanUndo => undo.Count != 0;
    public bool CanRedo => redo.Count != 0;
    public bool HasPreview => TestMode && (previewPose is not null || previewMotion is not null);
    public string PreviewName { get; private set; } = "";
    public bool HasMotion => previewMotion is not null;

    [RelayCommand]
    private void EditMotion()
    {
        if (previewMotion is not null)
        {
            editMotion(previewMotion.Id);
        }
    }
    public double PreviewDuration => previewMotion?.Duration ?? 1;
    public double PreviewTime
    {
        get => previewTime;
        set
        {
            if (!refreshing && double.IsFinite(value) && SetProperty(ref previewTime, Math.Clamp(value, 0, PreviewDuration)))
            {
                Update();
            }
        }
    }

    public void PreviewResource(ProjectResource resource, RigPose? pose, RigAnimation? animation)
    {
        mode = 4;
        previewResource = resource;
        PreviewName = resource.Name;
        previewTime = 0;
        previewPose = pose;
        previewMotion = animation;
        test = new(Draft.Id) { PoseId = pose?.Id, AnimationId = animation?.Id };
        Update();
    }

    public void RefreshPreview(ProjectDocument document)
    {
        if (previewResource is not { } previous)
        {
            return;
        }
        var current = document.Resources.FirstOrDefault(r => r.Id == previous.Id && !r.Missing);
        if (current == previous)
        {
            return;
        }
        try
        {
            var pose = current is { Extension: ".nvpose" } ? RigResources.Read<RigPose>(current) : null;
            var motion = current is not null && RigResources.IsAnimation(current) ? RigResources.Read<RigAnimation>(current) : null;
            if (current is null || (pose?.RigId ?? motion?.RigId) != Draft.Id)
            {
                throw RigBinding.Invalid(previous.Name);
            }
            previewResource = current;
            previewPose = pose;
            previewMotion = motion;
            previewTime = Math.Min(previewTime, PreviewDuration);
            PreviewName = current.Name;
            Update();
        }
        catch (InvalidDataException ex)
        {
            Status = ex.Message;
        }
    }

    private void ClearTest()
    {
        test = new(Draft.Id);
        previewResource = null;
        previewMotion = null;
        previewPose = null;
        previewTime = 0;
        PreviewName = "";
    }

    public bool MeshMode => Mode == 1;
    public bool WeightMode => Mode == 2;
    public bool ConstraintMode => Mode == 3;
    public bool TestMode => Mode == 4;
    public bool HasSlot => Slot is not null;
    public bool HasIk => Constraint is not null;
    public bool HasImages => Images.Length > 0;
    public bool HasVertex => Vertex is not null;
    public bool CanAddIk => !TestMode && Bone.ParentId.HasValue && !HasIk;
    public bool IsDisposed { get; private set; }
    public RigBone Bone => Draft.Bones[boneIndex];
    public RigSlot? Slot => Draft.Slots.ElementAtOrDefault(slotIndex);
    public RigVertex? Vertex => Slot?.Mesh.Vertices.ElementAtOrDefault(vertex);
    public RigIk? Constraint => Draft.Constraints.FirstOrDefault(ik => ik.BoneId == Bone.Id);
    public RigChoice[] Bones { get; private set; } = [];
    public RigChoice[] Parents { get; private set; } = [];
    public RigChoice[] Slots { get; private set; } = [];
    public ProjectAsset[] Images { get; private set; } = [];
    public string[] ImageNames { get; private set; } = [];
    public string[] Alternatives { get; private set; } = [];
    public event Action? Redraw;

    public string Status
    {
        get;
        set => SetProperty(ref field, value);
    } = "";

    public double Zoom
    {
        get;
        set => SetProperty(ref field, value);
    } = 1;

    public bool Wireframe
    {
        get;
        set => SetProperty(ref field, value);
    } = true;

    public bool Isolate
    {
        get;
        set => SetProperty(ref field, value);
    }

    public bool DrawArtwork
    {
        get;
        set => SetProperty(ref field, value);
    } = true;

    public double BrushRadius
    {
        get;
        set => SetProperty(ref field, value);
    } = 80;

    public double BrushStrength
    {
        get;
        set => SetProperty(ref field, value);
    } = .25;

    public int Columns
    {
        get;
        set => SetProperty(ref field, value);
    } = 6;

    public int Rows
    {
        get;
        set => SetProperty(ref field, value);
    } = 5;

    public int AlternativeIndex
    {
        get;
        set => SetProperty(ref field, value);
    } = -1;

    public bool InsertMode
    {
        get;
        set
        {
            if (SetProperty(ref field, value) && value)
            {
                ConnectMode = false;
            }
        }
    }

    public bool ConnectMode
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                triangle.Clear();
                if (value)
                {
                    InsertMode = false;
                }
            }
        }
    }


    public int Mode
    {
        get => mode;
        set
        {
            if (!refreshing && value >= 0 && mode != value)
            {
                triangle.Clear();
                mode = value;
                Update();
            }
        }
    }

    public int BoneIndex
    {
        get => boneIndex;
        set
        {
            if (!refreshing && value >= 0 && value < Draft.Bones.Length && value != boneIndex)
            {
                boneIndex = value;
                Update();
            }
        }
    }

    public int SlotIndex
    {
        get => Slot is null ? -1 : slotIndex;
        set
        {
            if (!refreshing && value >= 0 && value < Draft.Slots.Length && slotIndex != value)
            {
                triangle.Clear();
                slotIndex = value;
                imageIndex = Math.Max(0, Array.FindIndex(Images, i => i.Id == Slot?.ImageId));
                AlternativeIndex = -1;
                vertex = 0;
                Update();
            }
        }
    }

    public int ImageIndex
    {
        get => Images.Length > 0 ? imageIndex : -1;
        set
        {
            if (!refreshing && value >= 0 && value < Images.Length)
            {
                SetProperty(ref imageIndex, value);
            }
        }
    }

    public int VertexIndex
    {
        get => vertex;
        set
        {
            if (!refreshing && (uint)value < Slot?.Mesh.Vertices.Length && vertex != value)
            {
                vertex = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(Weight));
                OnPropertyChanged(nameof(VertexOpacity));
                Redraw?.Invoke();
            }
        }
    }

    public RigChoice? SelectedBone
    {
        get => Bones.FirstOrDefault(item => item.Id == Bone.Id);
        set => BoneIndex = Array.FindIndex(Draft.Bones, bone => bone.Id == value?.Id);
    }

    public RigChoice? SelectedSlot
    {
        get => Slots.ElementAtOrDefault(SlotIndex);
        set => SlotIndex = Array.IndexOf(Slots, value);
    }

    public RigChoice? SelectedParent
    {
        get => Parents.ElementAtOrDefault(ParentIndex);
        set => ParentIndex = Array.IndexOf(Parents, value);
    }

    public string BoneName
    {
        get => Bone.Name;
        set
        {
            if (!refreshing && !string.IsNullOrWhiteSpace(value) && value != Bone.Name)
            {
                SetBone(Bone with { Name = value });
            }
        }
    }

    public string SlotName
    {
        get => Slot?.Name ?? "";
        set
        {
            if (Slot is { } slot && !string.IsNullOrWhiteSpace(value) && value != slot.Name)
            {
                SetSlot(slot with { Name = value });
            }
        }
    }

    public string IkName
    {
        get => Constraint?.Name ?? "";
        set
        {
            if (Constraint is { } ik && !string.IsNullOrWhiteSpace(value) && value != ik.Name)
            {
                SetIk(ik with { Name = value });
            }
        }
    }

    public int ParentIndex
    {
        get => Array.FindIndex(Draft.Bones, b => b.Id == Bone.ParentId) + 1;
        set
        {
            if (refreshing || value < 0 || value > Draft.Bones.Length || value == ParentIndex)
            {
                return;
            }
            var parent = value == 0 ? null : Draft.Bones[value - 1];
            if (parent is not null && Ancestors(parent).Append(parent.Id).Contains(Bone.Id))
            {
                Status = UiLanguage.Get("Rig.Cycle");
                OnPropertyChanged();
                return;
            }
            var bone = Bone with { ParentId = parent?.Id };
            if (Binding is { } binding)
            {
                var relative = parent is null ? default : binding.Bind.Joints[parent.Id];
                var world = binding.Bind.Joints[Bone.Id];
                bone = bone with { Position = relative.Inverse(world.Origin), Rotation = world.Rotation - relative.Rotation };
            }
            SetBone(bone);
        }
    }

    public bool SlotVisible
    {
        get => Slot is { Hidden: false };
        set
        {
            if (Slot is { } slot && !refreshing && value != SlotVisible)
            {
                SetSlot(slot with { Hidden = !value });
            }
        }
    }

    public bool Locked
    {
        get => locked.Contains(Bone.Id);
        set
        {
            if (!refreshing && value != Locked)
            {
                if (value)
                {
                    locked.Add(Bone.Id);
                }
                else
                {
                    locked.Remove(Bone.Id);
                }
                OnPropertyChanged();
            }
        }
    }

    public double VertexOpacity
    {
        get => Vertex?.Opacity ?? 1;
        set
        {
            if (!refreshing && Vertex is { } selected && double.IsFinite(value) && Math.Abs(VertexOpacity - value) > 1e-9)
            {
                var vertices = Slot!.Mesh.Vertices.ToArray();
                vertices[vertex] = selected with { Opacity = Math.Clamp(value, 0, 1) };
                SetMesh(Slot.Mesh with { Vertices = vertices });
            }
        }
    }

    public double Weight
    {
        get => Vertex?.Weights.FirstOrDefault(w => w.BoneId == Bone.Id).Weight ?? 0;
        set
        {
            if (!refreshing && Vertex is { } selected && double.IsFinite(value) && Math.Abs(Weight - value) > 1e-9)
            {
                var vertices = Slot!.Mesh.Vertices.ToArray();
                vertices[vertex] = RigMeshTools.Paint(selected, Bone.Id, value, Draft.Bones, locked);
                SetMesh(Slot.Mesh with { Vertices = vertices });
            }
        }
    }

    public double Length
    {
        get => Bone.Length;
        set => SetBone(Bone with { Length = Math.Max(.001, value) });
    }

    public double Rotation
    {
        get => Bone.Rotation + (TestMode ? Frame?.Values[RigChannels.Rotation(Bone.Id)].Scalar ?? 0 : 0);
        set
        {
            if (TestMode)
            {
                if (!refreshing && double.IsFinite(value) && value != Rotation)
                {
                    SetTest(RigChannels.Rotation(Bone.Id), value - Bone.Rotation);
                }
            }
            else
            {
                SetBone(Bone with { Rotation = value });
            }
        }
    }

    public double Minimum
    {
        get => Bone.MinRotation;
        set => SetBone(Bone with { MinRotation = Math.Min(0, value) });
    }

    public double Maximum
    {
        get => Bone.MaxRotation;
        set => SetBone(Bone with { MaxRotation = Math.Max(0, value) });
    }

    public double Blend
    {
        get => TestMode && Constraint is { } ik && Frame is { } frame
            ? frame.Values[RigChannels.Weight(ik.Id)].Scalar : Constraint?.Weight ?? 0;
        set
        {
            if (Constraint is { } ik && !refreshing && double.IsFinite(value) && value != Blend)
            {
                if (TestMode)
                {
                    SetTest(RigChannels.Weight(ik.Id), Math.Clamp(value, 0, 1));
                }
                else
                {
                    SetIk(ik with { Weight = Math.Clamp(value, 0, 1) });
                }
            }
        }
    }

    public bool ReverseBend
    {
        get => Constraint?.Bend == -1;
        set
        {
            if (Constraint is { } ik && !refreshing && value != ReverseBend)
            {
                SetIk(ik with { Bend = value ? -1 : 1 });
            }
        }
    }

    private IEnumerable<Guid> Ancestors(RigBone bone)
    {
        HashSet<Guid> seen = [];
        while (bone.ParentId is { } parent && seen.Add(parent) &&
            Draft.Bones.FirstOrDefault(b => b.Id == parent) is { } previous)
        {
            yield return parent;
            bone = previous;
        }
    }

    private IEnumerable<RigChoice> BoneHierarchy()
    {
        // Keep the asset's bone order intact, including the ordering of siblings.
        var children = Draft.Bones.ToLookup(b => b.ParentId);
        Stack<(RigBone Bone, int Depth)> pending = [];
        void PushChildren(Guid? parent, int depth)
        {
            foreach (var bone in children[parent].Reverse())
            {
                pending.Push((bone, depth));
            }
        }
        PushChildren(null, 0);
        while (pending.TryPop(out var item))
        {
            yield return new(item.Bone.Id, new string(' ', 3 * item.Depth) + item.Bone.Name);
            PushChildren(item.Bone.Id, item.Depth + 1);
        }
    }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(Zoom) or nameof(Wireframe) or nameof(Isolate) or nameof(DrawArtwork))
        {
            Redraw?.Invoke();
        }
    }

    public void Update()
    {
        refreshing = true;
        try
        {
            boneIndex = Math.Clamp(boneIndex, 0, Draft.Bones.Length - 1);
            slotIndex = Math.Clamp(slotIndex, 0, Math.Max(0, Draft.Slots.Length - 1));
            vertex = Math.Clamp(vertex, 0, Math.Max(0, (Slot?.Mesh.Vertices.Length ?? 0) - 1));
            imageIndex = Math.Clamp(imageIndex, 0, Math.Max(0, Images.Length - 1));
            Status = "";
            Binding = null;
            Frame = null;
            foreach (var id in Draft.Images())
            {
                if (!textures.ContainsKey(id))
                {
                    textures.Add(id, load(id));
                }
            }
            var binding = new RigBinding(Draft);
            var frame = TestMode ? binding.Evaluate(test, previewTime, previewPose, previewMotion) : binding.Bind;
            Binding = binding;
            Frame = frame;
            if (frame.Unreachable.Length > 0)
            {
                Status = UiLanguage.Get("Rig.Unreachable");
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Status = ex.Message;
        }
        finally
        {
            if (dragging is null)
            {
                // Keep item collections stable while the selection changes. Replacing an ItemsSource resets its index.
                static T[] Refresh<T>(T[] current, IEnumerable<T> values)
                {
                    var next = values.ToArray();
                    return current.SequenceEqual(next) ? current : next;
                }
                Bones = Refresh(Bones, BoneHierarchy());
                Parents = Refresh(Parents, Draft.Bones.Select(b => new RigChoice(b.Id, b.Name)).Prepend(new(Guid.Empty, "—")));
                Slots = Refresh(Slots, Draft.Slots.Select(s => new RigChoice(s.Id, (s.Hidden ? "○ " : "● ") + s.Name)));
                ImageNames = Refresh(ImageNames, Images.Select(a => a.Name));
                Alternatives = Refresh(Alternatives, Slot?.Alternatives.Select((id, i) =>
                    $"{i + 1} · {Images.FirstOrDefault(a => a.Id == id)?.Name ?? "?"}") ?? []);
                OnPropertyChanged(nameof(Bones));
                OnPropertyChanged(nameof(Parents));
                OnPropertyChanged(nameof(Slots));
                OnPropertyChanged(nameof(ImageNames));
                OnPropertyChanged(nameof(Alternatives));
                OnPropertyChanged(string.Empty);
                OnPropertyChanged(nameof(SelectedParent));
                OnPropertyChanged(nameof(SelectedBone));
                OnPropertyChanged(nameof(SelectedSlot));
            }
            refreshing = false;
            Redraw?.Invoke();
        }
    }

    public void Reload(RigAsset asset)
    {
        _ = new RigBinding(asset);
        Draft = baseline = asset;
        dragging = null;
        previousTest = null;
        ClearTest();
        undo.Clear();
        redo.Clear();
        locked.Clear();
        triangle.Clear();
        RefreshImages();
    }

    [RelayCommand]
    public void RefreshImages()
    {
        ClearTextures();
        Images = images();
        Update();
    }

    private void Edit(RigAsset draft)
    {
        if (draft == Draft || refreshing)
        {
            return;
        }
        if (dragging is null)
        {
            undo.Push(Draft);
            redo.Clear();
        }
        Draft = draft;
        Update();
    }

    public void StartDrag()
    {
        dragging = Draft;
        previousTest = test;
    }

    public void EndDrag(bool cancel)
    {
        if (dragging is { } previous)
        {
            dragging = null;
            if (cancel)
            {
                Draft = previous;
                test = previousTest ?? test;
            }
            else if (previous != Draft)
            {
                undo.Push(previous);
                redo.Clear();
            }
            previousTest = null;
            Update();
        }
    }

    [RelayCommand]
    public void Undo()
    {
        if (undo.TryPop(out var item))
        {
            redo.Push(Draft);
            Draft = item;
            ClearTest();
            Update();
        }
    }

    [RelayCommand]
    public void Redo()
    {
        if (redo.TryPop(out var item))
        {
            undo.Push(Draft);
            Draft = item;
            Update();
        }
    }

    [RelayCommand]
    public async Task ApplyAsync()
    {
        var candidate = Draft;
        try
        {
            if (CanApply && await apply(candidate))
            {
                baseline = candidate;
                Update();
            }
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or InvalidDataException or UnauthorizedAccessException)
        {
            Status = e.Message;
        }
    }

    [RelayCommand]
    public void Discard()
    {
        Edit(baseline);
        ResetTest();
    }

    public void Dispose()
    {
        IsDisposed = true;
        ClearTextures();
    }

    private void ClearTextures()
    {
        foreach (var texture in textures.Values)
        {
            texture.Dispose();
        }
        textures.Clear();
    }
}
