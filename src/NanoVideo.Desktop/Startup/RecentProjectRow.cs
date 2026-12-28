using System.Globalization;
using NanoVideo.Application.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Startup;

internal sealed record RecentProjectRow(RecentProject Entry)
{
    public string Name => Entry.Name;
    public string Path => Entry.Path;
    public bool Pinned => Entry.Pinned;
    public bool Missing { get; } = !File.Exists(Entry.Path);
    public string PinLabel => UiLanguage.Get(Pinned ? "UnpinProject" : "PinProject");
    public string Initial => StringInfo.GetNextTextElement(Name).ToUpperInvariant();
}
