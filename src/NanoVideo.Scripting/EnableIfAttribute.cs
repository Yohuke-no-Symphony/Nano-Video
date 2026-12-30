namespace NanoVideo.Scripting;

[AttributeUsage(AttributeTargets.Property)]
public sealed class EnableIfAttribute(string member, object? equals = null) : Attribute
{
    public string Member { get; } = member;
    public object? Value { get; } = equals;
}
