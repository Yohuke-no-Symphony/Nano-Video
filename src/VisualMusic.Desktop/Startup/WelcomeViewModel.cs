using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using VisualMusic.Desktop.Studio;

namespace VisualMusic.Desktop.Startup;

internal sealed partial class WelcomeViewModel : ObservableObject
{
    private readonly StudioHost host;
    private RecentProjectRow[] rows = [];

    public WelcomeViewModel(StudioHost host)
    {
        this.host = host;
        Reload();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearch))]
    [NotifyPropertyChangedFor(nameof(EmptyText))]
    private string? search;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Empty))]
    private RecentProjectRow[] visible = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanOpen))]
    private RecentProjectRow? selected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string error = "";

    public bool CanOpen => Selected is { Missing: false };
    public bool HasError => Error.Length > 0;
    public bool Empty => Visible.Length == 0;
    public bool HasSearch => !string.IsNullOrWhiteSpace(Search);
    public string EmptyText => HasSearch ? "没有匹配的工程" : "暂无最近工程";

    private void Reload()
    {
        rows = host.Settings.Search("").Select(entry => new RecentProjectRow(entry)).ToArray();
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
            var recent = host.Settings.Recent;
            host.Configure(host.Settings with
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
                Error = "找不到工程所在目录，请检查磁盘连接或重新打开工程。";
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
