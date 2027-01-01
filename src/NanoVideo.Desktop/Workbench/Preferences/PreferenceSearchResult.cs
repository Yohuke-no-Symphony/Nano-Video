namespace NanoVideo.Desktop.Workbench;

internal sealed record PreferenceSearchResult(string Category, string Key, string? Section = null, ShortcutRow? Command = null,
    bool Literal = false, string? Keywords = null, string? Label = null)
{
    public string Title => Label ?? Command?.Title ?? (Literal ? Key : UiLanguage.Get(Key));

    public string Path
    {
        get
        {
            var page = string.Join(" › ", Category.Split('/').Select(key =>
                Literal || key == "MCP" ? key : UiLanguage.Get(key)));
            var group = Command?.Group ?? (Section is null ? "" : UiLanguage.Get(Section));
            var path = group.Length == 0 || page == group ? page : $"{page} › {group}";
            return Command?.Display is { Length: > 0 } gesture ? $"{path}  ·  {gesture}" : path;
        }
    }

    public bool Matches(string query) => Title.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
        Path.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
        Keywords?.Contains(query, StringComparison.CurrentCultureIgnoreCase) == true;
}
