using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting;

/// <summary>标记指定组件类型的编辑器。编译器只读取声明，不在编辑器进程运行工程代码。</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class CustomEditorAttribute(Type inspectedType, bool editorForChildClasses = false) : Attribute
{
    public CustomEditorAttribute(EffectRole role) : this(typeof(EffectInstance))
    {
        Role = role;
    }

    public EffectRole? Role { get; }
    public Type InspectedType { get; } = inspectedType;
    public bool EditorForChildClasses { get; } = editorForChildClasses;
}
