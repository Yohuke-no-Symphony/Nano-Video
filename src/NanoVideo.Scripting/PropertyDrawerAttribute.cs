using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting;

/// <summary>指定某个字段、特性或值类型的绘制器。内置效果通过角色和字段键精确寻址。</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class PropertyDrawerAttribute : Attribute
{
    public PropertyDrawerAttribute(Type target, bool includeDerived = false)
    {
        Target = target;
        IncludeDerived = includeDerived;
    }

    public PropertyDrawerAttribute(Type target, string field)
    {
        Target = target;
        Field = field;
    }

    public PropertyDrawerAttribute(EffectRole role, string field)
    {
        Role = role;
        Field = field;
    }

    public Type? Target { get; }
    public EffectRole? Role { get; }
    public string? Field { get; }
    public bool IncludeDerived { get; }
}
