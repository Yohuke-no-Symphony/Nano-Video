using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Media;
using NanoVideo.Pipeline;

namespace NanoVideo.Desktop.Studio;

internal sealed record SourceMediaInfo(VideoTime Duration, bool HasAudio, VideoTime AudioOffsetSeconds = default)
{
    public static async Task<SourceMediaInfo> ReadAsync(ProjectFile file, ProjectAsset asset, CancellationToken token,
        string? sourcePath = null)
    {
        token.ThrowIfCancellationRequested();
        var path = sourcePath ?? AssetCatalog.ResolvePlayback(file, asset);
        if (!System.IO.File.Exists(path))
        {
            throw new FileNotFoundException(UiLanguage.Get("SequenceInvalidMedia"), path);
        }
        var info = asset.Kind is AssetKind.Video or AssetKind.Audio ? await MediaProbe.ReadAsync(path, token) : null;
        VideoTime duration = asset.Kind switch
        {
            AssetKind.Image => file.Document.Defaults.ImageSeconds,
            AssetKind.Midi => (await MediaImporter.ReadScoreAsync(file.CacheProjectDirectory, asset, path, token)).DurationSeconds,
            _ => info!.DurationSeconds
        };
        if (duration <= 0 || !double.IsFinite(duration) ||
            asset.Kind == AssetKind.Video && !info!.HasVideo ||
            asset.Kind == AssetKind.Audio && !info!.HasAudio)
        {
            throw new InvalidDataException(UiLanguage.Get("SequenceInvalidMedia"));
        }
        return new(duration, info?.HasAudio == true && (asset.Kind != AssetKind.Video || asset.ImportSettings?.VideoAudio != false), info?.AudioOffsetSeconds ?? 0);
    }
}
