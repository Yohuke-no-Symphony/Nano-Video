namespace NanoVideo.Core.Projects;

/// <summary>未生效的预合成实例差异。来源、实例路径和属性键共同确定原目标。</summary>
public sealed record SuspendedCompositionOverride(Guid CompositionId, CompositionOverride Edit, bool Legacy = false);
