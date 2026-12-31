using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Assets;

internal static class AssetNames
{
    public static string Display(ProjectResource resource, bool showExtensions) =>
        Display(resource.Name, resource.Extension, showExtensions);

    public static string Display(string label, string extension, bool showExtensions, bool logicalName = false)
    {
        if (label.Length == 0 || extension.Length == 0)
        {
            return label;
        }
        if (label.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
        {
            return showExtensions || label.Length == extension.Length ? label : label[..^extension.Length];
        }
        // Timeline and graph names omit the file suffix in the project model.
        return showExtensions && logicalName ? label + extension : label;
    }
}
