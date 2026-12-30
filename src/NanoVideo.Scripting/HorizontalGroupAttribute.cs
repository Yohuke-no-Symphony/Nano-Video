namespace NanoVideo.Scripting;

[AttributeUsage(AttributeTargets.Property)]
public sealed class HorizontalGroupAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}
