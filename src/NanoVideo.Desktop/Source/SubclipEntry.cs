using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Source;

internal sealed class SubclipEntry(NamedSubclip item, ProjectAsset asset, double? duration, bool? hasAudio, bool missing)
{
    public NamedSubclip Item { get; } = item;
    public string? Issue { get; } = UnavailableReason(item, asset, duration, hasAudio, missing);
    public bool Available => Issue is null;
    public string Name => Item.Name;
    public string Icon => !Available ? "Warning" : asset.Kind switch
    {
        AssetKind.Image => "Image",
        AssetKind.Audio => "Waveform",
        AssetKind.Midi => "Note",
        _ when Item.Selection.Streams == SourceStreams.VideoOnly => "Screen",
        _ when Item.Selection.Streams == SourceStreams.AudioOnly => "Waveform",
        _ => "Video"
    };
    public string Range => $"{Time(Item.Selection.In)} – {Time(Item.Selection.Out)}";
    public string Length => Time(Item.Selection.Duration);
    public string Status => Issue is { } key ? UiLanguage.Get(key == "SourceRangeInvalid" ? "SourceOutOfBounds" : key) : asset.Kind == AssetKind.Video
        ? UiLanguage.Get(Item.Selection.Streams switch
        {
            SourceStreams.VideoOnly => "SourceVideo",
            SourceStreams.AudioOnly => "SourceSound",
            _ => "SourceAV"
        }) : UiLanguage.Get(asset.Kind == AssetKind.Image ? "AssetImages" : "Asset" + asset.Kind);
    public string Description => $"{Name} · {Detail} · {UiLanguage.Format("SourceRange", Time(Item.Selection.In), Time(Item.Selection.Out), Length)}";
    public string Hint => Available ? $"{Description}\n{UiLanguage.Get("SourceUse")}" : Description;
    private string Detail => Issue is { } reason ? UiLanguage.Get(reason) : Status;
    public override string ToString() => Description;
    private string Time(double time) => TimelineRange.Format(time, microseconds: asset.Kind == AssetKind.Audio);

    internal static string? UnavailableReason(NamedSubclip item, ProjectAsset asset, double? duration, bool? hasAudio, bool missing)
    {
        if (missing)
        {
            return "Missing";
        }
        if (!item.Selection.Accepts(asset, duration))
        {
            return "SourceRangeInvalid";
        }
        return item.Selection.Streams == SourceStreams.AudioOnly && hasAudio == false ? "SourceNoAudio" : null;
    }
}
