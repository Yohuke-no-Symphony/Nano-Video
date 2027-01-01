using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Startup;

internal sealed partial class WelcomeViewModel : ObservableObject
{
    internal StudioHost Host { get; }
    internal StudioController? Current { get; }
    public bool CanReturn => Current is not null;
    public Guid WindowId { get; } = Guid.NewGuid();
    private RecentProjectRow[] rows = [];

    public WelcomeViewModel(StudioHost host, StudioController? current = null)
    {
        Host = host;
        Current = current;
        Reload();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Available))]
    [NotifyPropertyChangedFor(nameof(CanOpen))]
    private bool busy;

    public bool Available => !Busy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearch))]
    [NotifyPropertyChangedFor(nameof(EmptyText))]
    private string? search;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Empty))]
    [NotifyPropertyChangedFor(nameof(Items))]
    private RecentProjectRow[] visible = [];

    public WelcomeItem[] Items => [.. Visible.GroupBy(row => row.Pinned)
        .SelectMany(group => group.Prepend<WelcomeItem>(new RecentProjectHeading(group.Key)))];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanOpen))]
    private RecentProjectRow? selected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string error = "";

    [ObservableProperty]
    private string? errorDetail;

    public bool CanOpen => Available && Selected is { Missing: false };
    public bool HasError => Error.Length > 0;
    public bool Empty => Visible.Length == 0;
    public bool HasSearch => !string.IsNullOrWhiteSpace(Search);
    public string EmptyText => UiLanguage.Get(HasSearch ? "NoMatchingProjects" : "NoRecentProjects");

    private void Reload()
    {
        rows = Host.Settings.Search("").Select(entry => new RecentProjectRow(entry)).ToArray();
        Refresh();
    }

    partial void OnSearchChanged(string? value) => Refresh();

    private void Refresh()
    {
        Error = "";
        var current = Selected?.Path;
        var query = Search?.Trim() ?? "";
        Visible = rows.Where(row => row.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
            || row.Path.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
        Selected = Visible.FirstOrDefault(row => row.Path == current) ?? Visible.FirstOrDefault(row => !row.Missing);
    }

    public void Update(RecentProjectRow row, bool remove)
    {
        try
        {
            var recent = Host.Settings.Recent;
            Host.Configure(Host.Settings with
            {
                Recent = remove ? recent.Where(entry => entry != row.Entry).ToArray()
                    : recent.Select(entry => entry == row.Entry ? entry with { Pinned = !entry.Pinned } : entry).ToArray()
            });
            Reload();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error = ex.Message;
        }
    }

    public void Reveal(RecentProjectRow row)
    {
        try
        {
            var folder = Path.GetDirectoryName(row.Path);
            if (!Directory.Exists(folder))
            {
                Error = UiLanguage.Get("ProjectFolderMissing");
                return;
            }
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
            Error = "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Error = ex.Message;
        }
    }
}
