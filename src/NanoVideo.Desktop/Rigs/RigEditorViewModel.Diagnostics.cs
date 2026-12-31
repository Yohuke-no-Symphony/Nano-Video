using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Rigs;

internal sealed partial class RigEditorViewModel
{
    public bool ShowInfluence { get; set => SetProperty(ref field, value); }
    public bool ShowDiagnostics { get; set => SetProperty(ref field, value); }
    public double StretchLimit { get; set => SetProperty(ref field, value); } = 1.5;
    public bool SmoothBrush { get; set => SetProperty(ref field, value); }
    public bool Heatmap { get; set => SetProperty(ref field, value); } = true;

    public double ColumnCount
    {
        get => Columns;
        set => Columns = int.CreateSaturating(value);
    }

    public double RowCount
    {
        get => Rows;
        set => Rows = int.CreateSaturating(value);
    }

    public double VertexNumber
    {
        get => VertexIndex;
        set => VertexIndex = int.CreateSaturating(value);
    }

    public double VertexLimit => Math.Max(0, (Slot?.Mesh.Vertices.Length ?? 1) - 1);

    private IReadOnlySet<Guid> LockedInfluences => protectedItems.Count == 0 ? locked : locked.Union(protectedItems).ToHashSet();

    [RelayCommand]
    private void LockOthers()
    {
        locked.UnionWith(Draft.Bones.Where(b => b.Id != Bone.Id).Select(b => b.Id));
        Locked = false;
        OnPropertyChanged(nameof(Locked));
        OnPropertyChanged(nameof(CanEditWeights));
    }

    [RelayCommand]
    private void ReleaseWeights()
    {
        locked.Clear();
        OnPropertyChanged(nameof(Locked));
        OnPropertyChanged(nameof(CanEditWeights));
    }

    private static RigVertex SmoothPoint(RigVertex current, RigVertex smooth, double ratio, IReadOnlySet<Guid> frozen)
    {
        var weights = current.Weights.Select(w => w with { Weight = w.Weight * (1 - ratio) })
            .Concat(smooth.Weights.Select(w => w with { Weight = w.Weight * ratio }))
            .GroupBy(w => w.BoneId).Select(g => new RigWeight(g.Key, g.Sum(w => w.Weight)));
        return RigMeshTools.Normalize(current, weights, frozen);
    }
}
