using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline;

/// <summary>The object, property and seconds local to its host uniquely identify a key. All vector components share this address.</summary>
public readonly record struct KeyframeAddress(PropertyReference Target, VideoTime LocalTime);
