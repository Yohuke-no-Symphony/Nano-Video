using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace VisualMusic.Desktop.Scenes;

internal sealed partial class TrackGroupViewModel : ObservableObject
{
    private readonly TrackGroupRow[] rows;

    public TrackGroupViewModel(string[] tracks, IReadOnlyList<string> groups, int[] defaults, int[] assignments)
    {
        rows = tracks.Select((track, index) => new TrackGroupRow(index + 1, track, groups,
            index < defaults.Length ? defaults[index] : -1,
            index < assignments.Length ? assignments[index] : -1)).ToArray();
        visible = rows;
    }

    public event Action<int[]?>? CloseRequested;
    public string Count => $"{Visible.Length} / {rows.Length} 轨";
    public bool Empty => Visible.Length == 0;
    public string EmptyText => rows.Length == 0 ? "暂无轨道" : "没有匹配的轨道";

    [ObservableProperty]
    private string? search;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Count))]
    [NotifyPropertyChangedFor(nameof(Empty))]
    private TrackGroupRow[] visible;

    partial void OnSearchChanged(string? value)
    {
        var term = value?.Trim();
        Visible = string.IsNullOrEmpty(term)
            ? rows
            : rows.Where(row => row.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Number.Contains(term, StringComparison.Ordinal)).ToArray();
    }

    [RelayCommand]
    private void Reset()
    {
        foreach (var row in rows)
        {
            row.SelectedIndex = 0;
        }
    }

    [RelayCommand]
    private void Save() => CloseRequested?.Invoke(rows.Select(row => row.SelectedIndex - 1).ToArray());

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(null);
}
