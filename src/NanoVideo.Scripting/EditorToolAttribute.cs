namespace NanoVideo.Scripting;

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class EditorToolAttribute(string path) : Attribute
{
    public string Path { get; } = path;
}
