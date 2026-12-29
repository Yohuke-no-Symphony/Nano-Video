namespace NanoVideo.Timeline;

/// <summary>仅用于本次换曲的时间目标。片段按起点，关键帧按原宿主局部秒数标识。</summary>
public sealed record BeatFollowTargets(Guid[] Clips, Guid[] Chapters, KeyframeAddress[] Keys)
{
    public static BeatFollowTargets Empty => new([], [], []);
    public bool IsEmpty => Clips.Length == 0 && Chapters.Length == 0 && Keys.Length == 0;
}
