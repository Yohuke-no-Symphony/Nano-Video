namespace VisualMusic.Scripting;

[AttributeUsage(AttributeTargets.Property)]
public sealed class OutputAttribute(string id, string name) : Attribute
{
    public string Id { get; } = id;
    public string Name { get; } = name;
}
