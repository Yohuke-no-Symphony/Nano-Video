using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Media;

namespace NanoVideo.Pipeline;

internal sealed partial class FramePipeline
{
    private readonly Dictionary<Guid, HashSet<Guid>> directScores = [];

    public IEnumerable<Track> BeatTracks => file.Document.Sequence.Tracks.Where(track =>
        track.Clips.Any(clip => clip.Kind == ClipKind.Midi && clip.AssetId is { } id && scores.ContainsKey(id)) ||
        directScores.Count > 0 && ProjectReferences.Effects(new() { Tracks = [track] })
            .Any(effect => directScores.ContainsKey(effect.Id)));

    /// <summary>自动模式查找所有轨道，指定轨道时仅在该轨道里查找。时间映射有歧义时留空。</summary>
    public MidiPosition? BeatAt(double timelineSeconds, Guid? trackId = null)
    {
        if (scores.Count == 0)
        {
            return null;
        }

        // 节拍显示只读取时间映射。播放头更新早于视觉组件求值，此处不能要求其输出已经存在。
        var sample = (preview?.Engine ?? engine).At(timelineSeconds, properties: null);
        (Guid Id, double Seconds, double Speed)? active = null;
        var ambiguous = false;
        foreach (var track in sample.Tracks)
        {
            if (trackId.HasValue && track.Track.Id != trackId)
            {
                continue;
            }
            foreach (var clip in track.Clips)
            {
                if (clip.Clip.Kind == ClipKind.Midi && clip.Clip.AssetId is { } id)
                {
                    Add(id, clip.SourceSeconds, clip.Clip.Speed);
                }
                if (directScores.Count == 0 || !track.PictureVisible || !clip.Clip.HasPicture)
                {
                    continue;
                }
                if (clip.Clip.Generator is { } generator)
                {
                    AddEffect(generator, clip.LocalSeconds);
                }
                foreach (var effect in clip.Clip.Effects)
                {
                    AddEffect(effect, clip.LocalSeconds);
                }
            }
            if (directScores.Count > 0 && track.PictureVisible &&
                (track.Track.Kind == TrackKind.Group || track.Clips.Any(c => c.Clip.HasPicture)))
            {
                foreach (var effect in track.Track.Effects)
                {
                    AddEffect(effect, timelineSeconds);
                }
                if (track.Transition is { } transition)
                {
                    AddEffect(transition.Effect, track.Progress * transition.Duration);
                }
            }
            if (ambiguous)
            {
                return null;
            }
        }
        if (active is not { } source || scores[source.Id].Score.PositionAt(source.Seconds) is not { } beat)
        {
            return null;
        }
        return beat with { Bpm = beat.Bpm * source.Speed };

        void Add(Guid id, double seconds, double speed)
        {
            if (!scores.TryGetValue(id, out var score) || seconds < 0 || seconds >= score.Score.DurationSeconds)
            {
                return;
            }
            var candidate = (id, seconds, speed);
            active ??= candidate;
            ambiguous |= active.Value != candidate;
        }

        void AddEffect(EffectInstance effect, double local)
        {
            if (!effect.Enabled || local < effect.Start || effect.Duration is { } duration && local >= effect.Start + duration ||
                !directScores.TryGetValue(effect.Id, out var inputs))
            {
                return;
            }
            foreach (var id in inputs)
            {
                Add(id, timelineSeconds, 1);
            }
        }
    }
}
