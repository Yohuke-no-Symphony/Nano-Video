using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Graph;

/// <summary>数值端口复用黑板声明 ID，外部依赖从实例的 Bindings 中解析。</summary>
public sealed record LayerEffectPort(Guid Id, string Label, LayerEffectPortKind Kind, PropertyReference Target);
