namespace VisualMusic.Scripting;

[AttributeUsage(AttributeTargets.Property)]
public sealed class InputAttribute(string id, string name, double defaultValue = 0) : Attribute
{
    public string Id { get; } = id;
    public string Name { get; } = name;
    public double DefaultValue { get; } = defaultValue;
}
