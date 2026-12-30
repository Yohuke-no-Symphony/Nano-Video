using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Diagnostics;

internal sealed class ConsoleViewModel : ObservableObject
{
    // Keep recent runs separately from current findings so clearing history preserves outstanding issues.
    internal const int HISTORY_CAPACITY = 10000;
    private readonly Queue<ConsoleEntry> history = [];
    private ConsoleEntry[] issues = [];
    private string query = "";
    private bool showHistory;
    private bool errors = true;
    private bool warnings = true;
    private bool messages = true;
    private bool collapse = true;
    private bool activeOnly;
    private bool canReturn;
    private Guid active;
    private ConsoleEntry? selected;

    public ConsoleViewModel()
    {
        Clear = new RelayCommand(ClearHistory);
    }

    public IRelayCommand Clear { get; }
    public IReadOnlyList<ConsoleEntry> Rows { get; private set; } = [];
    public string IssuesTitle => $"{UiLanguage.Get("Console.Issues")}  {issues.Length}";
    public string HistoryTitle => $"{UiLanguage.Get("Console.History")}  {history.Count}";
    public string EmptyTitle => UiLanguage.Get(ShowHistory ? "Console.NoLogs" : "Console.NoIssues");
    public bool IsEmpty => Rows.Count == 0;
    public bool HasDetails => Selected is not null;
    public bool HasTimeline => Selected?.TimelineId is not null;
    public bool HasGraph => Selected?.GraphId is not null;
    public bool HasAsset => Selected?.AssetId is not null;
    public bool CanReturn
    {
        get => canReturn;
        internal set => SetProperty(ref canReturn, value);
    }
    public bool ShowIssues
    {
        get => !showHistory;
        set => ShowHistory = !value;
    }
    public bool ShowHistory
    {
        get => showHistory;
        set
        {
            if (SetProperty(ref showHistory, value))
            {
                OnPropertyChanged(nameof(ShowIssues));
                Refresh();
            }
        }
    }
    public string Query
    {
        get => query;
        set => Update(ref query, value ?? "");
    }
    public bool Errors
    {
        get => errors;
        set => Update(ref errors, value);
    }
    public bool Warnings
    {
        get => warnings;
        set => Update(ref warnings, value);
    }
    public bool Messages
    {
        get => messages;
        set => Update(ref messages, value);
    }
    public bool Collapse
    {
        get => collapse;
        set => Update(ref collapse, value);
    }
    public bool ActiveOnly
    {
        get => activeOnly;
        set => Update(ref activeOnly, value);
    }
    public ConsoleEntry? Selected
    {
        get => selected;
        set
        {
            if (SetProperty(ref selected, value))
            {
                OnPropertyChanged(nameof(HasDetails));
                OnPropertyChanged(nameof(HasTimeline));
                OnPropertyChanged(nameof(HasGraph));
                OnPropertyChanged(nameof(HasAsset));
            }
        }
    }

    internal void SetIssues(Guid timeline, ConsoleEntry[] entries)
    {
        issues = entries;
        active = timeline;
        Refresh();
    }

    internal void Append(IEnumerable<ConsoleEntry> entries)
    {
        foreach (var item in entries)
        {
            history.Enqueue(item);
            if (history.Count > HISTORY_CAPACITY)
            {
                history.Dequeue();
            }
        }
        if (ShowHistory)
        {
            Refresh();
        }
        else
        {
            OnPropertyChanged(nameof(HistoryTitle));
        }
    }

    internal void Reset()
    {
        CanReturn = false;
        issues = [];
        history.Clear();
        Selected = null;
        ShowHistory = false;
        Refresh();
    }

    private void Update<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (SetProperty(ref field, value, name))
        {
            Refresh();
        }
    }

    private void ClearHistory()
    {
        history.Clear();
        Refresh();
    }

    private static ConsoleEntry Identity(ConsoleEntry entry) => entry with { Frame = null, Count = 1, Time = null };

    private void Refresh()
    {
        var original = Selected;
        var rows = new List<ConsoleEntry>();
        var groups = new Dictionary<ConsoleEntry, int>();
        var search = Query.Trim();
        IEnumerable<ConsoleEntry> source = ShowHistory ? history : issues;
        foreach (var item in source)
        {
            if (!(item.Error ? Errors : item.Warning ? Warnings : Messages) ||
                ActiveOnly && item.TimelineId is { } id && id != active ||
                search.Length > 0 && !item.Details.Contains(search, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (Collapse && ShowHistory)
            {
                var key = Identity(item);
                if (groups.TryGetValue(key, out var index))
                {
                    rows[index] = item with { Count = rows[index].Count + 1 };
                    continue;
                }
                groups[key] = rows.Count;
            }
            rows.Add(item);
        }
        Rows = rows;
        OnPropertyChanged(nameof(Rows));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(IssuesTitle));
        OnPropertyChanged(nameof(HistoryTitle));
        OnPropertyChanged(nameof(EmptyTitle));
        Selected = original is null ? null : rows.FirstOrDefault(item =>
            item == original || Collapse && Identity(item) == Identity(original));
    }
}
