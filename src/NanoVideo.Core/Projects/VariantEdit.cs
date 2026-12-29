namespace NanoVideo.Core.Projects;

/// <summary>接受源删除或类型替换时保留原本地修改，以便后续恢复或重新绑定。</summary>
public sealed record VariantEdit(Guid Id, string Path, Guid? ObjectId, string BaseVersion, string Original, string Local);
