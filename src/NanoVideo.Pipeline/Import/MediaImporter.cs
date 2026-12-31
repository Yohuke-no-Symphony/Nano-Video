using System.Text.Json;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Media;

namespace NanoVideo.Pipeline;

/// <summary>Prepares derived media without overwriting project sources or activating project code.</summary>
public static class MediaImporter
{
    public static async Task PrepareAsync(string projectDirectory, ProjectAsset asset, string path, CancellationToken token, bool force = false)
    {
        var settings = asset.ImportSettings ?? new();
        settings.Validate();
        token.ThrowIfCancellationRequested();
        switch (asset.Kind)
        {
            case AssetKind.Midi:
                _ = await ReadScoreAsync(projectDirectory, asset, path, token, force).ConfigureAwait(false);
                break;
            case AssetKind.Image:
            {
                using var image = await ImportedImage.OpenAsync(projectDirectory, path, settings, token,
                    warmThumbnail: true, force: force).ConfigureAwait(false);
                break;
            }
            case AssetKind.Video:
                using (var video = await VideoSource.OpenAsync(path, token, mode: HardwareMode.Cpu).ConfigureAwait(false))
                {
                    await ImportedVideo.PrepareAsync(projectDirectory, video, path, settings, token, force).ConfigureAwait(false);
                    if (settings.VideoAudio && video.HasAudio && settings.Preload)
                    {
                        await WarmAudioAsync().ConfigureAwait(false);
                    }
                }
                break;
            case AssetKind.Audio:
                if (settings.Preload)
                {
                    await WarmAudioAsync().ConfigureAwait(false);
                }
                else
                {
                    _ = await MediaProbe.ReadAsync(path, token).ConfigureAwait(false);
                }
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(asset));
        }

        async Task WarmAudioAsync()
        {
            var cache = new AudioSourceCache(ProjectCache.Resolve(projectDirectory, ProjectCache.AUDIO), force);
            using var analysis = await cache.LoadAsync(path, token, settings).ConfigureAwait(false);
            // A processed mono cache is derived from the same processed stereo source.
            if (!force || !settings.ProcessesAudio)
            {
                using var mix = await cache.LoadStereoAsync(path, analysis.ContentHash!, token, settings).ConfigureAwait(false);
            }
        }
    }

    public static async Task<EventScoreAsset> ReadScoreAsync(string projectDirectory, ProjectAsset asset,
        string path, CancellationToken token, bool force = false)
    {
        var settings = asset.ImportSettings ?? new();
        settings.Validate();
        // A generated score already contains its parent MIDI import transform.
        if (asset.Origin is not null && Path.GetExtension(path).Equals(".nvasset", StringComparison.OrdinalIgnoreCase))
        {
            settings = new();
        }
        var recipe = FormattableString.Invariant(
            $"score-v2-{settings.MidiTrack}-{settings.MidiChannel}-{settings.Transpose}-{settings.VelocityScale:R}");
        var cache = await MediaCache.OpenAsync(projectDirectory, path, recipe, token, force).ConfigureAwait(false);
        var bytes = await cache.ReadAsync("score", async () =>
        {
            var original = await EventScore.ReadAssetAsync(path, token).ConfigureAwait(false);
            var score = Transform(original, settings, token);
            return JsonSerializer.SerializeToUtf8Bytes(score);
        }, token).ConfigureAwait(false);
        var result = JsonSerializer.Deserialize<EventScoreAsset>(bytes) ?? throw new InvalidDataException();
        result.Validate();
        return result;
    }

    internal static async Task<EventScore> OpenScoreAsync(string directory, ProjectAsset asset, string path,
        CancellationToken token) =>
        EventScore.FromAsset(await ReadScoreAsync(directory, asset, path, token).ConfigureAwait(false));

    private static EventScoreAsset Transform(EventScoreAsset source, MediaImportSettings settings, CancellationToken token)
    {
        var names = source.TrackNames;
        var keys = source.TrackKeys.Length == 0 ? EventScore.IdentifyTracks(source.Notes, names.Length) : source.TrackKeys;
        var notes = new List<NoteEvent>();
        var channels = new List<int>();
        for (var i = 0; i < source.Notes.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var note = source.Notes[i];
            var channel = source.Channels.Length == 0 ? 0 : source.Channels[i];
            if (settings.MidiTrack >= 0 && settings.MidiTrack != note.Track ||
                channel != 0 && settings.MidiChannel != 0 && settings.MidiChannel != channel)
            {
                continue;
            }
            if (channel != 0)
            {
                channels.Add(channel);
            }
            notes.Add(note with
            {
                Pitch = Math.Clamp(note.Pitch + settings.Transpose, 0, 127),
                Velocity = (float)Math.Min(1d, note.Velocity * settings.VelocityScale)
            });
        }
        return new()
        {
            TrackNames = names, TrackKeys = keys, Channels = [.. channels], Notes = [.. notes],
            DurationSeconds = source.DurationSeconds, OffsetSeconds = source.OffsetSeconds, Division = source.Division,
            BarCount = source.BarCount, Meters = source.Meters, Tempos = source.Tempos, Markers = source.Markers
        };
    }
}
