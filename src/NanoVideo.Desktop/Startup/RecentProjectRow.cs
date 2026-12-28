using System.Globalization;
using NanoVideo.Application.Projects;

namespace NanoVideo.Desktop.Startup;

internal sealed record RecentProjectRow(RecentProject Entry)
{
    public string Name => Entry.Name;
    public string Path => Entry.Path;
    public bool Pinned => Entry.Pinned;
    public bool Missing { get; } = !File.Exists(Entry.Path);
    public string PinLabel => Pinned ? "取消置顶" : "置顶";
    public string Initial => StringInfo.GetNextTextElement(Name).ToUpperInvariant();
}
