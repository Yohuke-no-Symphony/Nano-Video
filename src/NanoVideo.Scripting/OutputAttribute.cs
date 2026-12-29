namespace NanoVideo.Scripting;

[AttributeUsage(AttributeTargets.Property)]
public sealed class OutputAttribute(string id, string name) : Attribute
{
    public string Id { get; } = id;
    public string Name { get; } = name;
    public string? Group { get; set; }
    public int Order { get; set; }
    public string? Unit { get; set; }
}
