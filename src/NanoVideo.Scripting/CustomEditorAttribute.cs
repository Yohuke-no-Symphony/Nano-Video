using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting;

/// <summary>Marks the editor for a component or asset type. The compiler reads declarations without running project code in the editor process.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class CustomEditorAttribute(Type inspectedType, bool editorForChildClasses = false) : Attribute
{
    public string? View { get; set; }

    public CustomEditorAttribute(EffectRole role) : this(typeof(EffectInstance))
    {
        Role = role;
    }

    public EffectRole? Role { get; }
    public Type InspectedType { get; } = inspectedType;
    public bool EditorForChildClasses { get; } = editorForChildClasses;
}
