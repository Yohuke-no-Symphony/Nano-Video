namespace NanoVideo.Scripting;

/// <summary>当前编译版本的编辑器注册。只记录声明，不持有工程的运行时类型。</summary>
public sealed record InspectorRegistration(Guid SourceId, string Editor, string Target,
    bool Drawer, string? Field, bool Inherit, bool Attribute)
{
    public bool Executable { get; init; }
}
