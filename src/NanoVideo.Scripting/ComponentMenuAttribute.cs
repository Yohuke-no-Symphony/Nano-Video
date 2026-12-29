namespace NanoVideo.Scripting;

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ComponentMenuAttribute(string path) : Attribute
{
    public string Path { get; } = path;
}
