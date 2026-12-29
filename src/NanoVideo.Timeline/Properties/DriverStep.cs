using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline;

public readonly record struct DriverStep(PropertyDriver Driver, PropertyValue? Input, PropertyValue Value, bool Applied);
