using NanoVideo.Core.Scripting;

namespace NanoVideo.Scripting;

/// <summary>只包含一次检查器交互所需的实例快照。字段绘制器限定在 Field 指定的子树中。</summary>
public sealed record InspectorRequest(string Target, ComponentInputs Inputs, Dictionary<string, InspectorValue> Values)
{
    public string? Field { get; init; }
    public string? Action { get; init; }
    public InspectorRegistration? Registration { get; init; }
    public Guid? ButtonSource { get; init; }
}
