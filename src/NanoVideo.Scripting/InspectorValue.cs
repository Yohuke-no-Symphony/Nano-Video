using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting;

/// <summary>检查器可读写的单项值。宿主依据声明再次校验类型、路径和取值范围。</summary>
public sealed record InspectorValue(PropertyValue? Number = null, ComponentLiteral? Literal = null,
    Guid? Reference = null, float[]? Series = null);
