using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Frames;

/// <summary>A single logical text range evaluated on the untrimmed source clock.</summary>
public readonly record struct TextCueSample(int Index, TextCue Cue, string Content, VideoTime Time)
{
    public int Start => Cue.Start;
    public int Length => Cue.Length;
    public int End => Cue.End;
    public string Text => Content[Start..End];
    public int Motion => Cue.Motion;
    public VideoTime StartSeconds => Cue.StartSeconds;
    public VideoTime EndSeconds => Cue.EndSeconds;
    public VideoTime Duration => EndSeconds - StartSeconds;
    public VideoTime LocalTime => Time - StartSeconds;
    public double Progress => Math.Clamp(LocalTime / Duration, 0, 1);
    public TextCuePhase Phase => Time < StartSeconds ? TextCuePhase.Before :
        Time < EndSeconds ? TextCuePhase.Active : TextCuePhase.After;
}
