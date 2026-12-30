namespace NanoVideo.Core.Projects;

/// <summary>布尔使用 true 或 false，枚举保存声明名，文本按原样保存。类型变化时保留原值。</summary>
public sealed record ComponentLiteral(string Type, string Value);
