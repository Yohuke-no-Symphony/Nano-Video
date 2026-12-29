namespace NanoVideo.Core.Projects;

/// <summary>源合成公开的属性。展示名称可修改，实例始终按 Address 绑定。</summary>
public sealed record CompositionParameter(Guid Id, string Name, CompositionAddress Address);
