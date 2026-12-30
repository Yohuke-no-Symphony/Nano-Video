namespace NanoVideo.Scripting;

[AttributeUsage(AttributeTargets.Property, AllowMultiple = true)]
public sealed class PresetAttribute(string label, object value) : Attribute
{
    public string Label { get; } = label;
    public object Value { get; } = value;
}
