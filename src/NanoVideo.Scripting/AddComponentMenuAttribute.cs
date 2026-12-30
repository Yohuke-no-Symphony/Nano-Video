namespace NanoVideo.Scripting;

/// <summary>Declares an available script component and its menu path. Supports the legacy ComponentMenu attribute.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class AddComponentMenuAttribute(string path) : Attribute
{
    public string Path { get; } = path;
}
