using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline;

/// <summary>一次外部控制器取样，包含目标独享的包络设置和合成、本地两套时间。</summary>
public readonly record struct DriverSignal(PropertyReference Target, PropertyDriver Driver, double Time, double LocalTime);
