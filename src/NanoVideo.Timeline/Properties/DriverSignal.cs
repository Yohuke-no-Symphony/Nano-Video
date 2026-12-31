using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline;

/// <summary>One external controller sample with target-specific envelope settings and both composition and local time.</summary>
public readonly record struct DriverSignal(PropertyReference Target, PropertyDriver Driver, VideoTime Time, VideoTime LocalTime);
