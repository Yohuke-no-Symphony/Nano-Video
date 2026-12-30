namespace NanoVideo.Core.Scripting;

/// <summary>Declares components required on the same host. References scripts by type or built-in components by stable ID.</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class RequireComponentAttribute : Attribute
{
    public RequireComponentAttribute(Type type, params Type[] additional)
    {
        Types = [type, .. additional];
    }

    public RequireComponentAttribute(string componentId)
    {
        ComponentId = componentId;
    }

    public IReadOnlyList<Type> Types { get; } = [];
    public string? ComponentId { get; }
}
