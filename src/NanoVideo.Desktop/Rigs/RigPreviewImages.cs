using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using SkiaSharp;

namespace NanoVideo.Desktop.Rigs;

internal static class RigPreviewImages
{
    internal static string Load(RigAsset asset, Dictionary<Guid, SKImage> textures, Func<Guid, SKImage> read,
        CancellationToken token = default)
    {
        if (asset.Slots.Length == 0)
        {
            return UiLanguage.Get("RigPreview.NoImages");
        }
        List<string> missing = [];
        foreach (var id in asset.Images())
        {
            token.ThrowIfCancellationRequested();
            if (!textures.ContainsKey(id))
            {
                try
                {
                    textures.Add(id, read(id));
                }
                catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    missing.Add(error.Message);
                }
            }
        }
        return missing.Count == 0 ? "" : UiLanguage.Get("Missing") + " · " + string.Join(", ", missing);
    }

    internal static string Warnings(string? mapping, string images) =>
        string.Join(" · ", new[] { mapping, images }.Where(item => !string.IsNullOrEmpty(item)));
}
