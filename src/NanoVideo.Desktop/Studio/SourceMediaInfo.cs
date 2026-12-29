using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Media;

namespace NanoVideo.Desktop.Studio;

internal sealed record SourceMediaInfo(double Duration, bool HasAudio, double AudioOffsetSeconds = 0)
{
    public static async Task<SourceMediaInfo> ReadAsync(ProjectFile file, ProjectAsset asset, CancellationToken token,
        string? sourcePath = null)
    {
        token.ThrowIfCancellationRequested();
        var path = sourcePath ?? AssetCatalog.Resolve(file, asset);
        if (!System.IO.File.Exists(path))
        {
            throw new FileNotFoundException(UiLanguage.Get("SequenceInvalidMedia"), path);
        }
        var info = asset.Kind is AssetKind.Video or AssetKind.Audio ? await MediaProbe.ReadAsync(path, token) : null;
        var duration = asset.Kind switch
        {
            AssetKind.Image => 5,
            AssetKind.Midi when Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase) =>
                await Task.Run(() => EventScore.Load(path).DurationSeconds, token),
            AssetKind.Midi => (await MidiSource.LoadAsync(path, token: token)).DurationSeconds,
            _ => info!.DurationSeconds
        };
        if (duration <= 0 || !double.IsFinite(duration) ||
            asset.Kind == AssetKind.Video && !info!.HasVideo ||
            asset.Kind == AssetKind.Audio && !info!.HasAudio)
        {
            throw new InvalidDataException(UiLanguage.Get("SequenceInvalidMedia"));
        }
        return new(duration, info?.HasAudio == true, info?.AudioOffsetSeconds ?? 0);
    }
}
