using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting;

[AttributeUsage(AttributeTargets.Property)]
public sealed class InputAttribute(string id, string name, double defaultValue = 0) : Attribute, NanoVideo.Core.Assets.IDataAssetField
{
    public InputAttribute(string id, string name, double x, double y) : this(id, name)
    {
        VectorDefaultValue = new(x, y);
    }

    public InputAttribute(string id, string name, double x, double y, double z) : this(id, name)
    {
        ExtendedDefaultValue = new(x, y, z);
    }

    public InputAttribute(string id, string name, object literal) : this(id, name)
    {
        Literal = literal;
    }

    public string Id { get; } = id;
    public string Name { get; } = name;
    public string? Group { get; set; }
    public int Order { get; set; }
    public string? Unit { get; set; }
    public ComponentObjectKind ObjectKind { get; set; }
    public bool Thumbnail { get; set; } = true;
    public double DefaultValue { get; } = defaultValue;
    public Vector2? VectorDefaultValue { get; }
    public PropertyValue? ExtendedDefaultValue { get; }
    public object? Literal { get; }
}
