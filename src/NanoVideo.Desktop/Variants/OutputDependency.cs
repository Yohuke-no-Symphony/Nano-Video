using NanoVideo.Application.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Variants;

internal sealed class OutputDependency(VersionDependency item, string icon)
{
    public string Name => item.Path;
    public string Status => UiLanguage.Get(item.Stored ? "VersionCopied" : "VersionExternal");
    public string Icon { get; } = icon;
    public bool External => !item.Stored;
    public string Size => FormatSize(item.Length);

    internal static string FormatSize(long bytes)
    {
        var suffixes = new[] { "B", "KiB", "MiB", "GiB", "TiB", "PiB", "EiB" };
        var count = (double)bytes;
        var index = 0;
        while (count >= 1024)
        {
            index++;
            count /= 1024;
        }
        return $"{count:0.##} {suffixes[index]}";
    }
}
