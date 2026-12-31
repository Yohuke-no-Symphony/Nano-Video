using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Diagnostics;
using NanoVideo.Desktop.Workbench;
using SkiaSharp;

namespace NanoVideo.Desktop.Rigs;

internal sealed partial class RigEditorViewModel : ObservableObject, IEditorHistory, IDisposable
{
    private readonly Stack<RigAsset> undo = [];
    private readonly Stack<RigAsset> redo = [];
    private readonly Stack<RigInstance> testUndo = [];
    private readonly Stack<RigInstance> testRedo = [];
    private readonly HashSet<Guid> locked = [];
    private readonly Func<RigAsset, Task<bool>> apply;
    private readonly Func<ProjectAsset[]> images;
    private readonly Func<Guid, SKImage> load;
    private readonly Action<Guid> editMotion;
    private readonly EditorFeedback feedback;
    private readonly EditorFeedback sourceFeedback;
    private readonly Dictionary<Guid, SKImage> textures = [];
    private RigAsset baseline;
    private RigAsset? dragging;
    private RigInstance test;
    private RigInstance? previousTest;
    private RigFrame? previousFrame;
    private RigPose? previewPose;
    private RigAnimation? previewMotion;
    private ProjectResource? previewResource;
    private double previewTime;
    private int boneIndex;
    private int slotIndex;
    private (Guid? SlotId, Guid Id)? imageCandidate;
    private int mode;
    private int vertex;
    private bool refreshing;

    public RigEditorViewModel(RigAsset asset, Func<ProjectAsset[]> images, Func<Guid, SKImage> load,
        Func<RigAsset, Task<bool>> apply, Action<Guid> editMotion, Action<string, string>? log = null)
    {
        Binding = new RigBinding(asset);
        Draft = baseline = asset;
        this.images = images;
        this.load = load;
        this.apply = apply;
        this.editMotion = editMotion;
        feedback = new(log);
        sourceFeedback = new(log);
        test = new(asset.Id);
        RefreshImages();
    }

    public RigAsset Draft { get; private set; }
    public RigBinding? Binding { get; private set; }
    public RigFrame? Frame { get; private set; }
    public IReadOnlyDictionary<Guid, SKImage> Textures => textures;
    public bool Dirty => Draft != baseline;
    public bool CanApply => Dirty && Binding is not null;
    public bool CanUndo => TestMode ? testUndo.Count != 0 : undo.Count != 0;
    public bool CanRedo => TestMode ? testRedo.Count != 0 : redo.Count != 0;
    public bool HasPreview => TestMode && (previewPose is not null || previewMotion is not null);
    internal ProjectResource? Resource
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(DraftName));
            }
        }
    }
    public string DraftName => Resource is null ? "" : AssetNames.Display(Resource, ShowFileExtensions);
    public string PreviewName => previewResource is null ? "" : AssetNames.Display(previewResource, ShowFileExtensions);
    public bool ShowFileExtensions
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                var selected = AlternativeIndex;
                RefreshImageNames();
                RefreshAlternatives();
                OnPropertyChanged(nameof(DraftName));
                OnPropertyChanged(nameof(PreviewName));
                OnPropertyChanged(nameof(ImageIndex));
                AlternativeIndex = selected;
            }
        }
    } = true;
    public bool HasMotion => PreviewDuration > 0;
    public bool CanEditMotion => previewResource is { } item && RigResources.IsAnimation(item);

    [RelayCommand]
    private void EditMotion()
    {
        if (CanEditMotion)
        {
            editMotion(previewResource!.Id);
        }
    }
    public double PreviewDuration => previewMotion?.Duration ?? 0;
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
        ClearTest();
        mode = 4;
        previewResource = resource;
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
            sourceFeedback.SetIssue(null);
            return;
        }
        var current = document.Resources.FirstOrDefault(r => r.Id == previous.Id && !r.Missing);
        if (current == previous)
        {
            sourceFeedback.SetIssue(null);
            return;
        }
        try
        {
            var pose = current is not null && RigResources.IsPose(current) ? RigResources.Read<RigPose>(current) : null;
            var motion = current is not null && pose is null && RigResources.IsAnimation(current) ? RigResources.Read<RigAnimation>(current) : null;
            if (current is null || (pose?.RigId ?? motion?.RigId) != Draft.Id)
            {
                throw RigBinding.Invalid(previous.Name);
            }
            if (test.PoseId != pose?.Id || test.AnimationId != motion?.Id)
            {
                PreviewResource(current, pose, motion);
                sourceFeedback.SetIssue(null);
                return;
            }
            previewResource = current;
            previewPose = pose;
            previewMotion = motion;
            previewTime = Math.Min(previewTime, PreviewDuration);
            sourceFeedback.SetIssue(null);
            Update();
        }
        catch (InvalidDataException ex)
        {
            ReportSourceIssue(ex.Message);
        }
    }

    private void ClearTest()
    {
        testUndo.Clear();
        testRedo.Clear();
        previousTest = null;
        previousFrame = null;
        test = new(Draft.Id);
        previewResource = null;
        previewMotion = null;
        previewPose = null;
        previewTime = 0;
    }

    public bool MeshMode => Mode == 1;
    public bool WeightMode => Mode == 2;
    public bool ConstraintMode => Mode == 3;
    public bool TestMode => Mode == 4;
    public bool ShowBoneFields => BoneMode || TestMode;
    public bool ShowConstraintFields => ConstraintMode || TestMode && HasIk;
    public bool ShowSlotFields => BoneMode || MeshMode || WeightMode;
    public bool NeedsParentForIk => ConstraintMode && !Bone.ParentId.HasValue;
    public bool HasSlot => Slot is not null;
    public bool HasIk => Constraint is not null;
    public bool HasImages => Images.Length > 0;
    public bool HasVertex => Vertex is not null;
    public bool CanAddIk => BoneEditable && !TestMode && Bone.ParentId.HasValue && !HasIk;
    public bool IsDisposed { get; private set; }
    public RigBone Bone => Draft.Bones[boneIndex];
    public RigSlot? Slot => Draft.Slots.ElementAtOrDefault(slotIndex);
    public RigVertex? Vertex => Slot?.Mesh.Vertices.ElementAtOrDefault(vertex);
    public RigIk? Constraint => Draft.Constraints.FirstOrDefault(ik => ik.BoneId == Bone.Id);
    public RigChoice[] Parents { get; private set; } = [];
    public ProjectAsset[] Images { get; private set; } = [];
    public string[] ImageNames { get; private set; } = [];
    public string[] Alternatives { get; private set; } = [];
    public event Action? Redraw;

    public string Status => sourceFeedback.Status.Length > 0 ? sourceFeedback.Status : feedback.Status;

    public void ReportSourceIssue(string message) => sourceFeedback.SetIssue(message);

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

    public RigWeightBrush Brush { get; set => SetProperty(ref field, value); } = RigWeightBrush.Add;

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

    public RigMeshTool MeshTool
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                triangle.Clear();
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
                RefreshBoneSelection();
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
                AlternativeIndex = -1;
                vertex = 0;
                Update();
            }
        }
    }

    public int ImageIndex
    {
        get => (imageCandidate?.Id ?? Slot?.ImageId) is { } id
            ? Array.FindIndex(Images, image => image.Id == id)
            : HasImages ? 0 : -1;
        set
        {
            if (!refreshing && (uint)value < Images.Length && value != ImageIndex)
            {
                var id = Images[value].Id;
                imageCandidate = id == Slot?.ImageId ? null : (Slot?.Id, id);
                OnPropertyChanged();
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
                OnPropertyChanged(nameof(VertexNumber));
                OnPropertyChanged(nameof(Weight));
                OnPropertyChanged(nameof(VertexOpacity));
                Redraw?.Invoke();
            }
        }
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
            if (refreshing || TestMode || value < 0 || value > Draft.Bones.Length || value == ParentIndex)
            {
                return;
            }
            var parent = value == 0 ? null : Draft.Bones[value - 1];
            if (parent is not null && Ancestors(parent).Append(parent.Id).Contains(Bone.Id))
            {
                feedback.Report("Warning", UiLanguage.Get("Rig.Cycle"));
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
                OnPropertyChanged(nameof(CanEditWeights));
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
            if (!refreshing && CanEditWeights && Vertex is { } selected && double.IsFinite(value) && Math.Abs(Weight - value) > 1e-9)
            {
                var vertices = Slot!.Mesh.Vertices.ToArray();
                vertices[vertex] = RigMeshTools.Paint(selected, Bone.Id, value, Draft.Bones, LockedInfluences);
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

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(Zoom) or nameof(Wireframe) or nameof(Isolate) or nameof(DrawArtwork) or
            nameof(ShowInfluence) or nameof(ShowDiagnostics) or nameof(StretchLimit) or nameof(Heatmap) or nameof(BrushRadius))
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
            if (imageCandidate is { } candidate && (candidate.SlotId != Slot?.Id || candidate.Id == Slot?.ImageId))
            {
                imageCandidate = null;
            }
            foreach (var id in Draft.Images())
            {
                if (!textures.ContainsKey(id))
                {
                    textures.Add(id, load(id));
                }
            }
            var binding = Binding is { } previous && ReferenceEquals(previous.Asset, Draft) ? previous : new RigBinding(Draft);
            var frame = TestMode ? binding.Evaluate(test, previewTime, previewPose, previewMotion) : binding.Bind;
            Binding = binding;
            Frame = frame;
            feedback.SetIssue(frame.Unreachable.Length > 0 ? UiLanguage.Get("Rig.Unreachable") : null, "Warning");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Binding = null;
            Frame = null;
            feedback.SetIssue(ex.Message);
        }
        finally
        {
            if (dragging is null)
            {
                Parents = Refresh(Parents, Draft.Bones.Select(b => new RigChoice(b.Id, b.Name)).Prepend(new(Guid.Empty, "—")));
                RefreshAlternatives();
                RefreshTree();
                OnPropertyChanged(nameof(Parents));
                OnPropertyChanged(string.Empty);
                OnPropertyChanged(nameof(SelectedParent));
            }
            refreshing = false;
            Redraw?.Invoke();
        }
    }

    public void Reload(RigAsset asset)
    {
        Binding = new RigBinding(asset);
        sourceFeedback.SetIssue(null);
        Draft = baseline = asset;
        imageCandidate = null;
        dragging = null;
        ClearTest();
        undo.Clear();
        redo.Clear();
        locked.Clear();
        triangle.Clear();
        RefreshImages();
    }

    // Replacing an ItemsSource resets its index even when the labels have not changed.
    private static T[] Refresh<T>(T[] current, IEnumerable<T> values)
    {
        var next = values.ToArray();
        return current.SequenceEqual(next) ? current : next;
    }

    private void RefreshImageNames()
    {
        ImageNames = Refresh(ImageNames, Images.Select(image => image.Alias is not null || image.Origin is not null
            ? image.Name : AssetNames.Display(image.Name, Path.GetExtension(image.Path), ShowFileExtensions)));
        OnPropertyChanged(nameof(ImageNames));
    }

    private void RefreshAlternatives()
    {
        string Label(Guid id)
        {
            var index = Array.FindIndex(Images, image => image.Id == id);
            return index < 0 ? "?" : ImageNames[index];
        }
        Alternatives = Refresh(Alternatives, Slot?.Alternatives.Select((id, i) => $"{i + 1} · {Label(id)}") ?? []);
        OnPropertyChanged(nameof(Alternatives));
    }

    [RelayCommand]
    public void RefreshImages()
    {
        ClearTextures();
        Images = images();
        RefreshImageNames();
        if (imageCandidate is { } candidate && !Images.Any(image => image.Id == candidate.Id))
        {
            imageCandidate = null;
        }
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
        if (dragging is not null)
        {
            return;
        }
        dragging = Draft;
        previousTest = test;
        previousFrame = TestMode ? Frame : null;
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
            else if (previousTest is { } pose && test != pose)
            {
                if (previousFrame is { } frame && test.Overrides.All(pair =>
                    frame.Values.TryGetValue(pair.Key, out var value) && value == pair.Value))
                {
                    test = pose;
                }
                else
                {
                    testUndo.Push(pose);
                    testRedo.Clear();
                }
            }
            else if (previous != Draft)
            {
                if (Draft with { Bones = previous.Bones } == previous && Draft.Bones.SequenceEqual(previous.Bones))
                {
                    Draft = previous;
                }
                else
                {
                    undo.Push(previous);
                    redo.Clear();
                }
            }
            previousTest = null;
            previousFrame = null;
            Update();
        }
    }

    [RelayCommand]
    public void Undo() => RestoreHistory(true);

    [RelayCommand]
    public void Redo() => RestoreHistory(false);

    private void RestoreHistory(bool backward)
    {
        if (dragging is not null)
        {
            return;
        }
        if (TestMode)
        {
            if ((backward ? testUndo : testRedo).TryPop(out var pose))
            {
                (backward ? testRedo : testUndo).Push(test);
                test = pose;
                Update();
            }
            return;
        }
        if ((backward ? undo : redo).TryPop(out var item))
        {
            (backward ? redo : undo).Push(Draft);
            var previousBone = Bone.Id;
            var previousLayer = Slot?.Id;
            Draft = item;
            imageCandidate = null;
            boneIndex = Math.Max(0, Array.FindIndex(item.Bones, b => b.Id == previousBone));
            slotIndex = Math.Max(0, Array.FindIndex(item.Slots, s => s.Id == previousLayer));
            ClearTest();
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
            feedback.Report("Error", e.Message);
        }
    }

    [RelayCommand]
    public void Discard()
    {
        imageCandidate = null;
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
