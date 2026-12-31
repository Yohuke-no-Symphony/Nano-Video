using System.Collections.Immutable;
using System.Text.Json.Serialization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Frames;

/// <summary>Immutable text context for the evaluated timeline instance. Ranges use logical UTF-16 offsets.</summary>
public sealed record TextTimingSnapshot(Guid ClipId, string Content, ImmutableArray<TextCue> Cues, VideoTime Time, double Speed = 1)
{
    [JsonIgnore]
    public int ActiveIndex
    {
        get
        {
            var index = LowerBound(Time, false);
            return index < Cues.Length && Cues[index].StartSeconds <= Time ? index : -1;
        }
    }

    [JsonIgnore]
    public TextCueSample? Current => Sample(ActiveIndex);

    [JsonIgnore]
    public double Progress => Current?.Progress ?? 0;

    /// <summary>Tests the half-open interval (previous frame, current frame] without storing playback state.</summary>
    public bool Crossed(VideoTime frameDuration, bool end, int? index = null)
    {
        var previous = Time - frameDuration * Speed;
        if (index.HasValue)
        {
            return Sample(index.Value) is { } cue && Hit(end ? cue.EndSeconds : cue.StartSeconds);
        }
        var first = LowerBound(previous, false);
        for (var i = first; i < Cues.Length && Cues[i].StartSeconds <= Time; i++)
        {
            if (Hit(end ? Cues[i].EndSeconds : Cues[i].StartSeconds))
            {
                return true;
            }
        }
        return false;

        bool Hit(VideoTime point) => previous < point && point <= Time;
    }

    public TextCueSample? Sample(int index) =>
        (uint)index < (uint)Cues.Length ? new(index, Cues[index], Content, Time) : null;

    public TextCueSample? FindByOffset(int offset)
    {
        var index = LowerBound(offset, true);
        return index < Cues.Length && Cues[index].Start <= offset ? Sample(index) : null;
    }

    // First range whose end is strictly after the given time or character.
    private int LowerBound(double value, bool character)
    {
        var first = 0;
        var last = Cues.Length;
        while (first < last)
        {
            var mid = first + (last - first) / 2;
            if ((character ? Cues[mid].End : Cues[mid].EndSeconds) <= value)
            {
                first = mid + 1;
            }
            else
            {
                last = mid;
            }
        }
        return first;
    }

    /// <summary>Builds a snapshot from a clip-relative time before component offsets.</summary>
    public static TextTimingSnapshot? At(Clip? clip, VideoTime localSeconds)
    {
        if (clip is not { Kind: ClipKind.Text, ContentDisabled: false, Text: { } text })
        {
            return null;
        }
        return new(clip.Id, text.Content, [.. text.Timing], (localSeconds + clip.LocalOffset) * clip.Speed, clip.Speed);
    }
}
