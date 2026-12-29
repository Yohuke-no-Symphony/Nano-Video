using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Variants;

internal sealed partial class VariantUpdateViewModel : ObservableObject, IAsyncDisposable
{
    private readonly ProjectFile file;
    private readonly bool trusted;
    private readonly CompositionUpdate initial;
    private readonly Dictionary<string, (VariantConflict Conflict, VariantResolution Choice)> decisions = [];
    private CompositionUpdate update;
    private VariantTree tree;
    private VariantTreeNode selected = null!;
    private VariantTarget? target;

    internal VariantUpdateViewModel(ProjectFile file, CompositionUpdate update, double seconds, bool trusted)
    {
        this.file = file;
        this.trusted = trusted;
        this.seconds = double.IsFinite(seconds) ? Math.Max(0, seconds) : 0;
        initial = this.update = update;
        tree = new(update, decisions);
        Artworks = [tree.Target(update.VariantId), .. update.AffectedTimelineIds.Select(tree.Target)];
        Artwork = Artworks[0];
        Selected = tree.Leaves.FirstOrDefault() ?? tree.Roots[0];
    }

    public CompositionUpdate Update => update;
    public string Name => update.Current.Name;
    public string SourceName => tree.Target(update.SourceId).Name;
    public string Affected => UiLanguage.Format("VariantAffected", update.AffectedTimelineIds.Length);
    public string Remaining => update.Conflicts.Length > 0 ? UiLanguage.Format("VariantPending", update.Conflicts.Length) :
        UiLanguage.Get(decisions.Count > 0 ? "VariantResolved" : "VariantAutomatic");
    public bool CanApply => update.CanApply;
    public VariantTarget[] Artworks { get; }
    public bool Multiple => Artworks.Length > 1;
    public VariantTreeNode[] Roots => tree.Roots;
    public VariantTreeNode Selected
    {
        get => selected;
        set
        {
            if (value is null || !SetProperty(ref selected, value))
            {
                return;
            }
            var detail = value;
            while (detail.Change is null && detail.Children.Count != 0)
            {
                detail = detail.Children[0];
            }
            Detail = detail;
            Targets = detail.Conflict?.Targets.Select(tree.Target).ToArray() ?? [];
            OnPropertyChanged(nameof(Detail));
            OnPropertyChanged(nameof(Targets));
            OnPropertyChanged(nameof(HasTargets));
            Target = Targets.FirstOrDefault();
        }
    }

    public VariantTreeNode Detail { get; private set; } = null!;
    public VariantTarget[] Targets { get; private set; } = [];
    public bool HasTargets => Targets.Length > 0;
    public VariantTarget? Target
    {
        get => target;
        set => SetProperty(ref target, value);
    }

    [RelayCommand]
    private void Choose(VariantChoice choice)
    {
        if (Detail.Conflict is not { } conflict || !Detail.NeedsChoice)
        {
            return;
        }
        var useTarget = choice is VariantChoice.PlaceBefore or VariantChoice.PlaceAfter or VariantChoice.Rebind;
        if (useTarget && Target is null)
        {
            return;
        }
        var resolution = new VariantResolution(choice, useTarget ? Target?.Id : null);
        var result = Resolve(update, conflict.Id, resolution);
        decisions[conflict.Id] = (conflict, resolution);
        Refresh(result, result.Conflicts.FirstOrDefault()?.Id ?? conflict.Id);
    }

    [RelayCommand]
    private void Revisit()
    {
        if (Detail.Change is not { } selectedChange || !decisions.Remove(selectedChange.Id))
        {
            return;
        }
        // Rebinding can create additional choices. Replay only those still present on the new branch.
        var result = initial;
        foreach (var (id, saved) in decisions.ToArray())
        {
            var conflict = result.Conflicts.FirstOrDefault(c => c.Id == id);
            if (conflict is null || saved.Choice.TargetId is { } targetId && !conflict.Targets.Contains(targetId))
            {
                decisions.Remove(id);
                continue;
            }
            result = Resolve(result, id, saved.Choice);
        }
        Refresh(result, selectedChange.Id);
    }

    private static CompositionUpdate Resolve(CompositionUpdate update, string id, VariantResolution choice) =>
        CompositionVariants.Resolve(update, new Dictionary<string, VariantResolution> { [id] = choice });

    private void Refresh(CompositionUpdate result, string id)
    {
        update = result;
        tree = new(result, decisions);
        OnPropertyChanged(nameof(Update));
        OnPropertyChanged(nameof(Roots));
        OnPropertyChanged(nameof(CanApply));
        OnPropertyChanged(nameof(Remaining));
        Selected = tree.Leaves.FirstOrDefault(item => item.Change?.Id == id) ?? tree.Leaves.FirstOrDefault() ?? Roots[0];
        RequestPreview();
    }
}
