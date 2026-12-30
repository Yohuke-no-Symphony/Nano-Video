namespace NanoVideo.Core.Scripting;

/// <summary>声明同一宿主上需要的组件。可按类型引用脚本或按稳定标识引用内置组件。</summary>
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
