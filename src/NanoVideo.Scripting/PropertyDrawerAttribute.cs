using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting;

/// <summary>Specifies a drawer for a field, attribute or value type. Identifies built-in effect fields by role and field key.</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class PropertyDrawerAttribute : Attribute
{
    public string? View { get; set; }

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
