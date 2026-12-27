namespace VisualMusic.Scripting;

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class NodeMenuAttribute(string path) : Attribute
{
    public string Path { get; } = path;
}
