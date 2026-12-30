using NanoVideo.Application.Projects;

namespace NanoVideo.Desktop.Variants;

internal sealed class OutputDependency(VersionDependency item, string icon)
{
    public string Name => item.Path;
    public string Icon { get; } = icon;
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
