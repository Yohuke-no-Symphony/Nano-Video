using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Music;

internal sealed record MusicReplacementChoice(ProjectAsset Asset, SourceSelection? Range, string Label)
{
    public static MusicReplacementChoice[] Create(ProjectDocument document, Guid previousId, SourceSelection? current)
    {
        var assets = document.Assets.Where(asset => SourceCompatibility.Accepts(AssetKind.Audio, asset.Kind))
            .ToDictionary(asset => asset.Id);
        var choices = new List<MusicReplacementChoice>();
        void Add(SourceSelection selection, string name)
        {
            if (assets.TryGetValue(selection.AssetId, out var asset) && selection.Streams != SourceStreams.VideoOnly)
            {
                var label = UiLanguage.Format("ReplaceMusicRange", name, asset.Name, selection.In, selection.Out);
                choices.Add(new(asset, selection, label));
            }
        }
        if (current != null)
        {
            Add(current, UiLanguage.Get("ReplaceMusicMonitor"));
        }
        foreach (var item in document.Subclips.Where(item => item.Selection != current))
        {
            Add(item.Selection, item.Name);
        }
        choices.AddRange(assets.Values.OrderBy(asset => asset.Id == previousId).ThenBy(asset => asset.Name)
            .Select(asset => new MusicReplacementChoice(asset, null, asset.Name)));
        return [.. choices];
    }
}
