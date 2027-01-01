namespace NanoVideo.Scripting;

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class PreferencesAttribute(string path) : Attribute
{
    public string Path { get; } = path;
    public string? Id { get; set; }
    public string[] Keywords { get; set; } = [];
}
