namespace NanoVideo.Scripting;

/// <summary>声明可添加的脚本组件及其菜单路径，兼容旧的 ComponentMenu。</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class AddComponentMenuAttribute(string path) : Attribute
{
    public string Path { get; } = path;
}
