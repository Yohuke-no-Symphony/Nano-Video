namespace NanoVideo.Desktop.Rendering;

internal readonly record struct PlaybackPass(Guid Visual, long Animation, long Requested, long Render,
    long Canvas, PlaybackDraw Draw, long Completed);
