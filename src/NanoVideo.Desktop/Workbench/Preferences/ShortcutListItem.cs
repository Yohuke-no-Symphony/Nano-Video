namespace NanoVideo.Desktop.Workbench;

internal sealed record ShortcutListItem(string Section, ShortcutRow? Row = null)
{
    public bool IsCommand => Row is not null;
}
