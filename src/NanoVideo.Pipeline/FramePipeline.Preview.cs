using NanoVideo.Core.Projects;
using NanoVideo.Timeline;

namespace NanoVideo.Pipeline;

internal sealed partial class FramePipeline
{
    private TimelineEngine? previewEngine;

    // 只替换下一帧的采样索引。已在求值的帧继续使用自己的 TimelineSample。
    public bool TryUpdateVisuals(ProjectDocument next)
    {
        var loaded = file.Document;
        if (!SameResources(loaded, next) ||
            loaded.Sequence with { Tracks = next.Sequence.Tracks } != next.Sequence ||
            loaded.Sequence.Tracks.Length != next.Sequence.Tracks.Length)
        {
            return false;
        }
        for (var i = 0; i < next.Sequence.Tracks.Length; i++)
        {
            if (!CanReuseTrack(loaded.Sequence.Tracks[i], next.Sequence.Tracks[i]))
            {
                return false;
            }
        }
        var updated = next.Sequence == loaded.Sequence ? engine : new TimelineEngine(next.Sequence);
        if (updated.Duration != SourceDuration)
        {
            return false;
        }
        previewEngine = updated;
        return true;
    }

    private static bool SameResources(ProjectDocument loaded, ProjectDocument next)
    {
        // 保存会重新生成索引和活动时间线的存档副本。其他时间线可能被预合成引用，必须保持不变。
        var indexed = loaded with
        {
            Sequence = next.Sequence, Timelines = next.Timelines, TimelineFiles = next.TimelineFiles,
            GraphFiles = next.GraphFiles, Assets = next.Assets, Scripts = next.Scripts, Graphs = next.Graphs
        };
        return indexed == next && loaded.Assets.SequenceEqual(next.Assets) &&
            loaded.Scripts.SequenceEqual(next.Scripts) && loaded.Graphs.SequenceEqual(next.Graphs) &&
            (loaded.Timelines == next.Timelines || loaded.Timelines.Where(t => t.Id != loaded.TimelineId)
                .SequenceEqual(next.Timelines.Where(t => t.Id != next.TimelineId)));
    }

    private static bool CanReuseTrack(Track original, Track next)
    {
        if (original == next)
        {
            return true;
        }
        var track = original with
        {
            Transform = next.Transform, Curves = next.Curves, Clips = next.Clips, Transitions = next.Transitions
        };
        if (track != next || !original.Transitions.SequenceEqual(next.Transitions) ||
            !SameVolume(original.Curves, next.Curves) || original.Clips.Length != next.Clips.Length)
        {
            return false;
        }
        for (var i = 0; i < next.Clips.Length; i++)
        {
            var clip = original.Clips[i];
            var edited = next.Clips[i];
            if (clip == edited)
            {
                continue;
            }
            var visual = clip with
            {
                Transform = edited.Transform, Curves = edited.Curves, Box = edited.Box, Mask = edited.Mask,
                Text = edited.Text, Shape = edited.Shape, FocusX = edited.FocusX, FocusY = edited.FocusY,
                Start = clip.Kind is ClipKind.Text or ClipKind.Shape or ClipKind.Image ? edited.Start : clip.Start
            };
            if (visual != edited || !SameVolume(clip.Curves, edited.Curves))
            {
                return false;
            }
        }
        return true;
    }

    private static bool SameVolume(AnimationCurve[] before, AnimationCurve[] after) =>
        before == after || before.Where(c => c.Property == nameof(Clip.Volume))
            .SequenceEqual(after.Where(c => c.Property == nameof(Clip.Volume)));
}
