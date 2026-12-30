namespace NanoVideo.Timeline;

/// <summary>Timing targets for the current song replacement. Clips use their start time and keys use seconds local to the original host.</summary>
public sealed record BeatFollowTargets(Guid[] Clips, Guid[] Chapters, KeyframeAddress[] Keys)
{
    public static BeatFollowTargets Empty => new([], [], []);
    public bool IsEmpty => Clips.Length == 0 && Chapters.Length == 0 && Keys.Length == 0;
}
