namespace NanoVideo.Core.Projects;

/// <summary>合成实例内的属性地址。效果使用实例标识，属性使用稳定键名。</summary>
public readonly record struct PropertyReference(Guid ObjectId, string Property);
