using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline;

/// <summary>对象、属性与该属性宿主内的局部秒数唯一确定一个键。向量的所有分量共用此地址。</summary>
public readonly record struct KeyframeAddress(PropertyReference Target, double LocalTime);
