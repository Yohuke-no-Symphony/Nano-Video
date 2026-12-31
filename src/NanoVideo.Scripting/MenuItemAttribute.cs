namespace NanoVideo.Scripting;

/// <summary>Marks an editor command or its validator. Use the same path for both.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = false)]
public sealed class MenuItemAttribute(string path, bool validate = false, int priority = 1000) : Attribute
{
    public string Path { get; } = path;
    public bool Validate { get; set; } = validate;
    public int Priority { get; set; } = priority;
    public string? Shortcut { get; set; }
}
