namespace NanoVideo.Core.Projects;

/// <summary>A half-open time interval local to the property host.</summary>
public readonly record struct DriverInterval(VideoTime In, VideoTime Out)
{
    public bool Contains(VideoTime time) => In <= time && time < Out;
}
