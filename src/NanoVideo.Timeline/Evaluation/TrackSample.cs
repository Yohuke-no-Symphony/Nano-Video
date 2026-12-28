using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline;

public sealed record TrackSample(Track Track, ClipSample[] Clips, Transition? Transition, double Progress,
    ClipTransform Transform, bool PictureVisible = true);
