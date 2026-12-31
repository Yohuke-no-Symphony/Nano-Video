using System.Collections.Immutable;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;

namespace NanoVideo.Pipeline;

internal sealed partial class FramePipeline
{
    private readonly HashSet<(Guid Id, AssetKind Kind)> componentSources = [];
    private readonly Dictionary<(Guid Id, AssetKind Kind), SampledSource> componentMixes = [];

    private static Clip[] ActiveSourceClips(Track track, VideoTime time, Func<Clip, bool> accepts)
    {
        var active = track.Clips.Where(c => c.Start <= time && time < c.End && accepts(c))
            .OrderByDescending(c => c.Start).ToArray();
        // Match TopPicture's representative side during a crossfade while retaining both samples.
        if (active.Length == 2 && Array.Find(track.Transitions, cut => cut.RightId == active[0].Id &&
            cut.LeftId == active[1].Id) is { } transition && time < active[0].Start + transition.Duration / 2)
        {
            (active[0], active[1]) = (active[1], active[0]);
        }
        return active;
    }

    private MediaSourceSnapshot? ComponentSource(TimelineSequence sequence, Guid id, AssetKind kind, VideoTime time,
        out bool valid)
    {
        valid = componentSources.Contains((id, kind));
        if (!valid)
        {
            return null;
        }

        ImmutableArray<MediaSourceSample> active;
        if (SourceInfo(id) is { } direct)
        {
            active = [new(null, null, id, null, time, 1, direct)];
        }
        else
        {
            var track = Array.Find(sequence.Tracks, item => item.Id == id || item.Clips.Any(c => c.Id == id));
            if (track is null)
            {
                valid = false;
                return null;
            }
            var clips = ActiveSourceClips(track, time, c =>
                (id == track.Id || id == c.Id) && SourceCompatibility.Accepts(kind, c));
            if (clips.Length == 0)
            {
                return null;
            }
            active = [.. clips.Select(c => new MediaSourceSample(track.Id, c.Id, c.AssetId, c.Kind,
                c.SourceTime(time), c.Speed, c.AssetId is { } asset ? SourceInfo(asset) : null))];
        }

        var first = active[0];
        if (kind == AssetKind.Image)
        {
            if (first.ClipId is null && first.Media is { HasVideo: true } video &&
                (time < 0 || time >= video.DurationSeconds))
            {
                return null;
            }
            return new(id, kind, first.SourceTime, active);
        }

        var source = componentMixes.TryGetValue((id, kind), out var mix)
            ? mix with { Seconds = time }
            : first.AssetId is { } assetId ? ReadSource(assetId, first.SourceTime, kind == AssetKind.Audio) : default;
        if (kind == AssetKind.Audio)
        {
            if (source.Audio is null && source.Mix?.HasAudio != true)
            {
                valid = false;
                return null;
            }
            if (source.Audio is { } stream && (source.Seconds < 0 || source.Seconds >= stream.DurationSeconds))
            {
                return null;
            }
            var analysis = source.Analyze();
            return new(id, kind, source.Seconds, active)
            {
                Audio = new(analysis.Energy, [.. analysis.Spectrum], [.. analysis.Waveform])
            };
        }
        if (source.Notes is not { } score)
        {
            valid = false;
            return null;
        }
        if (source.Seconds < 0 || source.Seconds >= score.Score.DurationSeconds)
        {
            return null;
        }
        // Query uses half-open windows. Include notes starting at this instant without retaining notes ending here.
        return new(id, kind, source.Seconds, active)
        {
            Notes = [.. score.Query(source.Seconds, Math.BitIncrement(source.Seconds))]
        };
    }

    private AssetMediaInfo? SourceInfo(Guid id)
    {
        if (videos.TryGetValue(id, out var video))
        {
            var info = video.Info;
            return new(info.DurationSeconds, info.Width, info.Height, info.HasAudio, info.HasVideo,
                info.FrameRate, info.SampleRate, info.Channels);
        }
        if (importedImages.TryGetValue(id, out var image))
        {
            return new(0, image.LogicalSize.Width, image.LogicalSize.Height, false, false);
        }
        if (tracks.TryGetValue(id, out var audio))
        {
            return new(audio.DurationSeconds, 0, 0, true, false, SampleRate: audio.SampleRate);
        }
        return scores.TryGetValue(id, out var notes) ? new(notes.Score.DurationSeconds, 0, 0, false, false) : null;
    }
}
