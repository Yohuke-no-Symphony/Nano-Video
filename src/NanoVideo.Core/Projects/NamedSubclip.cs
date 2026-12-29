namespace NanoVideo.Core.Projects;

/// <summary>项目内可复用的源选段。放置时复制区间，后续编辑不影响已有剪辑。</summary>
public sealed record NamedSubclip(Guid Id, string Name, SourceSelection Selection);
