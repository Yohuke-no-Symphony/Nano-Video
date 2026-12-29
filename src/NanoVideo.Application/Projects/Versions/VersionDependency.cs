namespace NanoVideo.Application.Projects;

/// <summary>记录原始路径与真实字节的摘要。外链只有显式保留副本时才有 Stored 标记。</summary>
public sealed record VersionDependency(Guid Id, string Kind, string Path, string Hash, long Length, bool Linked, bool Stored);
