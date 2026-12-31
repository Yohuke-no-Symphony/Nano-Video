using Avalonia;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rigs;

internal sealed partial class RigEditorViewModel
{
    private readonly List<int> triangle = [];

    public Vector2 LocalPosition => TestMode && Frame is { } frame
        ? Bone.Position + frame.Values[RigChannels.Position(Bone.Id)].Vector : Bone.Position;

    public Vector2 Target => TestMode && Constraint is { } ik && Frame is { } frame
        ? frame.Values[RigChannels.Target(ik.Id)].Vector : Constraint?.Target ?? default;

    private void SetTest(string key, PropertyValue value)
    {
        if (!BoneEditable || Frame?.Values.TryGetValue(key, out var current) == true && current == value)
        {
            return;
        }
        if (dragging is null)
        {
            testUndo.Push(test);
            testRedo.Clear();
        }
        test = test.With(key, value);
        Update();
    }

    private void SetPosition(Vector2 position)
    {
        if (TestMode)
        {
            SetTest(RigChannels.Position(Bone.Id), position - Bone.Position);
        }
        else
        {
            SetBone(Bone with { Position = position });
        }
    }

    private void SetTarget(RigIk ik, Vector2 position)
    {
        if (TestMode)
        {
            SetTest(RigChannels.Target(ik.Id), position);
        }
        else if (ik.Target != position)
        {
            SetIk(ik with { Target = position });
        }
    }

    [RelayCommand]
    private void PreviewPosition(Point p)
    {
        if (dragging is null)
        {
            StartDrag();
        }
        SetPosition(new(p.X, p.Y));
    }

    [RelayCommand]
    private void PreviewTarget(Point p)
    {
        if (Constraint is { } ik)
        {
            if (dragging is null)
            {
                StartDrag();
            }
            SetTarget(ik, new(p.X, p.Y));
        }
    }

    [RelayCommand]
    private void CancelVector() => EndDrag(true);

    [RelayCommand]
    private void Position(Point p)
    {
        SetPosition(new(p.X, p.Y));
        EndDrag(false);
    }

    [RelayCommand]
    private void IkPosition(Point p)
    {
        if (Constraint is { } ik)
        {
            SetTarget(ik, new(p.X, p.Y));
        }
        EndDrag(false);
    }

    private void SetBone(RigBone next)
    {
        if (!refreshing && BoneEditable && next != Bone)
        {
            Edit(Draft with { Bones = Draft.Bones.Select(b => b.Id == next.Id ? next : b).ToArray() });
        }
    }

    private void SetIk(RigIk next)
    {
        if (BoneEditable && next != Constraint)
        {
            Edit(Draft with { Constraints = Draft.Constraints.Select(c => c.Id == next.Id ? next : c).ToArray() });
        }
    }

    private void SetSlot(RigSlot next)
    {
        if (LayerEditable && next != Slot)
        {
            Edit(Draft with { Slots = Draft.Slots.Select(s => s.Id == next.Id ? next : s).ToArray() });
        }
    }

    private void SetMesh(RigMesh mesh) => SetSlot(Slot! with { Mesh = mesh });

    [RelayCommand]
    private void AddBone()
    {
        var name = UiLanguage.Get("Rig.Bone") + " " + (Draft.Bones.Length + 1);
        collapsed.Remove(Bone.Id);
        var child = new RigBone(Guid.NewGuid(), name, new(Bone.Length, 0), Bone.Length) { ParentId = Bone.Id };
        boneIndex = Draft.Bones.Length;
        Edit(Draft with { Bones = [.. Draft.Bones, child] });
    }

    [RelayCommand]
    private void RemoveBone()
    {
        if (!CanRemoveBone)
        {
            return;
        }
        var id = Bone.Id;
        if (Draft.Bones.Length <= 1 || Draft.Bones.Any(b => b.ParentId == id) || HasIk ||
            Draft.Slots.Any(s => s.Mesh.Vertices.Any(v => v.Weights.Any(w => w.BoneId == id && w.Weight > 0))))
        {
            feedback.Report("Warning", UiLanguage.Get("Rig.BoneInUse"));
            return;
        }
        var slots = Draft.Slots.Select(s => s with { Mesh = s.Mesh with
        {
            Vertices = s.Mesh.Vertices.Select(v => v with
            {
                Weights = v.Weights.Where(w => w.BoneId != id).ToArray()
            }).ToArray()
        } }).ToArray();
        ClearTest();
        Edit(Draft with { Bones = Draft.Bones.Where(b => b.Id != id).ToArray(), Slots = slots });
    }

    [RelayCommand]
    private void AddConstraint()
    {
        if (CanAddIk && Binding is { } binding)
        {
            var target = binding.Bind.Joints[Bone.Id].Transform(new(Bone.Length, 0));
            Edit(Draft with { Constraints = [.. Draft.Constraints, new(Guid.NewGuid(), Bone.Name + " IK", Bone.Id, target)] });
        }
    }

    [RelayCommand]
    private void RemoveConstraint()
    {
        if (!BoneEditable)
        {
            return;
        }
        ClearTest();
        Edit(Draft with { Constraints = Draft.Constraints.Where(c => c.BoneId != Bone.Id).ToArray() });
    }

    [RelayCommand]
    private void AddSlot()
    {
        if (Images.ElementAtOrDefault(ImageIndex) is { } image)
        {
            var slot = new RigSlot(Guid.NewGuid(), image.Name, image.Id,
                RigMesh.Grid(Bone.Id, default, new(Draft.Width, Draft.Height)));
            slotIndex = Draft.Slots.Length;
            Edit(Draft with { Slots = [.. Draft.Slots, slot] });
        }
    }

    [RelayCommand]
    private void AssignImage()
    {
        if (Slot is { } slot && Images.ElementAtOrDefault(ImageIndex) is { } image)
        {
            SetSlot(slot with { ImageId = image.Id });
        }
    }

    [RelayCommand]
    private void AddAlternative()
    {
        if (Slot is { } slot && Images.ElementAtOrDefault(ImageIndex) is { } image &&
            slot.ImageId != image.Id && !slot.Alternatives.Contains(image.Id))
        {
            SetSlot(slot with { Alternatives = [.. slot.Alternatives, image.Id] });
        }
    }

    [RelayCommand]
    private void RemoveAlternative()
    {
        if (Slot is { } slot && (uint)AlternativeIndex < slot.Alternatives.Length)
        {
            SetSlot(slot with { Alternatives = slot.Alternatives.Where((_, i) => i != AlternativeIndex).ToArray() });
        }
    }

    [RelayCommand]
    private void RemoveSlot()
    {
        if (CanRemoveLayer && Slot is { } slot)
        {
            Edit(Draft with { Slots = Draft.Slots.Where(s => s.Id != slot.Id).ToArray() });
        }
    }

    [RelayCommand]
    private void Generate()
    {
        if (Slot is not null && Columns > 0 && Rows > 0)
        {
            try
            {
                SetMesh(RigMesh.Grid(Bone.Id, default, new(Draft.Width, Draft.Height), Columns, Rows));
            }
            catch (OverflowException)
            {
                feedback.Report("Warning", UiLanguage.Format("Rig.Invalid", nameof(RigMesh)));
            }
        }
    }

    [RelayCommand]
    private void DeleteVertex()
    {
        if (Vertex is not null)
        {
            SetMesh(RigMeshTools.Delete(Slot!.Mesh, VertexIndex));
        }
    }

    [RelayCommand]
    private void AutoWeight()
    {
        if (Slot is { } slot)
        {
            try
            {
                var skeleton = new RigBinding(Draft with { Slots = [] });
                SetMesh(RigMeshTools.Auto(slot.Mesh, skeleton, LockedInfluences));
            }
            catch (InvalidDataException ex)
            {
                feedback.Report("Error", ex.Message);
            }
        }
    }

    [RelayCommand]
    private void Smooth()
    {
        if (Slot is { } slot)
        {
            SetMesh(RigMeshTools.Smooth(slot.Mesh, LockedInfluences));
        }
    }

    [RelayCommand]
    private void Normalize()
    {
        if (Slot is { } slot)
        {
            var frozen = LockedInfluences;
            SetMesh(slot.Mesh with { Vertices = slot.Mesh.Vertices.Select(v =>
                RigMeshTools.Normalize(v, v.Weights, frozen)).ToArray() });
        }
    }

    [RelayCommand]
    private void ResetTest()
    {
        ClearTest();
        mode = 0;
        Update();
    }

    public void Paint(Vector2 point)
    {
        if (Slot is not { } slot || !CanEditWeights || BrushRadius <= 0)
        {
            return;
        }
        var frozen = LockedInfluences;
        var smooth = Brush == RigWeightBrush.Smooth ? RigMeshTools.Smooth(slot.Mesh, frozen).Vertices : null;
        var vertices = slot.Mesh.Vertices.ToArray();
        var changed = false;
        for (var i = 0; i < vertices.Length; i++)
        {
            var v = vertices[i];
            var distance = RigJoint.Distance(v.Position - point);
            if (distance < BrushRadius)
            {
                var previous = v.Weights.FirstOrDefault(w => w.BoneId == Bone.Id).Weight;
                var strength = BrushStrength * (1 - distance / BrushRadius);
                vertices[i] = smooth is null
                    ? RigMeshTools.Paint(v, Bone.Id, previous + (Brush == RigWeightBrush.Erase ? -strength : strength), Draft.Bones, frozen)
                    : SmoothPoint(v, smooth[i], strength, frozen);
                changed = true;
            }
        }
        if (changed)
        {
            SetMesh(slot.Mesh with { Vertices = vertices });
        }
    }

    public void EditFace(Vector2 point)
    {
        if (Slot is not { } slot)
        {
            return;
        }
        try
        {
            if (MeshTool == RigMeshTool.Insert)
            {
                triangle.Clear();
                SetMesh(RigMeshTools.Insert(slot.Mesh, point));
                VertexIndex = slot.Mesh.Vertices.Length;
            }
            else if (MeshTool == RigMeshTool.Face)
            {
                triangle.Add(vertex);
                feedback.Report("Info", $"{UiLanguage.Get("Rig.Vertex")} · {string.Join(" → ", triangle)}");
                if (triangle.Count == 3)
                {
                    var indices = triangle.ToArray();
                    triangle.Clear();
                    SetMesh(RigMeshTools.ToggleTriangle(slot.Mesh, indices[0], indices[1], indices[2]));
                }
            }
        }
        catch (InvalidDataException ex)
        {
            feedback.Report("Warning", ex.Message);
        }
    }

    public void MoveHandle(Vector2 position, bool pivot)
    {
        if (WeightMode)
        {
            Paint(position);
        }
        else if (MeshMode)
        {
            if (Slot is { } slot && Vertex is not null)
            {
                SetMesh(RigMeshTools.Move(slot.Mesh, vertex, position, true));
            }
        }
        else if ((ConstraintMode || TestMode) && Constraint is { } ik)
        {
            SetTarget(ik, position);
        }
        else if ((Mode == 0 || TestMode) && Binding is { } binding)
        {
            var parent = Bone.ParentId is { } id ? binding.Bind.Joints[id] : default;
            var local = parent.Inverse(position);
            var direction = local - Bone.Position;
            if (TestMode)
            {
                var joint = Frame!.Joints[Bone.Id];
                var delta = RigJoint.Direction(position - joint.Origin) - joint.Rotation;
                var key = RigChannels.Rotation(Bone.Id);
                SetTest(key, Frame.Values[key].Scalar + Math.IEEERemainder(delta, 360));
            }
            else if (TransformTool == 1 || TransformTool == 0 && pivot)
            {
                SetBone(Bone with { Position = local });
            }
            else if (RigJoint.Distance(direction) > .001)
            {
                SetBone(Bone with
                {
                    Length = TransformTool == 2 ? Bone.Length : RigJoint.Distance(direction),
                    Rotation = TransformTool == 3 ? Bone.Rotation : RigJoint.Direction(direction)
                });
            }
        }
    }
}
