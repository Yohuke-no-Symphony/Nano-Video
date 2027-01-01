namespace NanoVideo.Desktop.Workbench;

internal sealed record PreferenceSearchResult(string Category, string Key, string? Section = null, ShortcutRow? Command = null)
{
    public string Title => Command?.Title ?? UiLanguage.Get(Key);

    public string Path
    {
        get
        {
            var page = Category == "MCP" ? Category : UiLanguage.Get(Category);
            var group = Command?.Group ?? (Section is null ? "" : UiLanguage.Get(Section));
            var path = group.Length == 0 || page == group ? page : $"{page} › {group}";
            return Command?.Display is { Length: > 0 } gesture ? $"{path}  ·  {gesture}" : path;
        }
    }

    public bool Matches(string query) => Title.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
        Path.Contains(query, StringComparison.CurrentCultureIgnoreCase);
}
