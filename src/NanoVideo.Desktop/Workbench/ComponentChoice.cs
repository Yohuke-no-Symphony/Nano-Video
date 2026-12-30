namespace NanoVideo.Desktop.Workbench;

internal sealed record ComponentChoice(string Id, string[] Path, string Icon, Action? Attach = null,
    string? Reason = null, string? Source = null)
{
    public string Name => Path[^1];
    public bool Folder => Attach is null;
    public bool Available => Reason is null;
    public string? Detail => Reason ?? Source;
    public bool HasDetail => !string.IsNullOrEmpty(Detail);
    public string SearchText => string.Join(" / ", Path) + " " + Source + " " + Id;
}
