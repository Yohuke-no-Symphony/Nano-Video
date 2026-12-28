using NanoVideo.Application.Library;

namespace NanoVideo.Desktop.Startup;

internal sealed record ProjectChoice(string Name, string Icon, LibraryEntry? Template = null, bool Blank = false)
{
    public string Origin => Template?.OriginLabel ?? "基础";
}
