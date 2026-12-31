namespace NanoVideo.Scripting;

/// <summary>Registers a persistent tool in the Window menu. Place its source under Assets/Editor/.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class EditorWindowMenuAttribute(string path) : Attribute
{
    public string Path { get; } = path;
    public string? Id { get; set; }
    public string? View { get; set; }
}
