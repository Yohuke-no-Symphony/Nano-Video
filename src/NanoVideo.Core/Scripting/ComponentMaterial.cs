using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Scripting;

/// <summary>A material or shader graph mounted on the current component's host. Writes last for one Evaluate call.</summary>
public readonly record struct ComponentMaterial(Guid EffectId, Guid MaterialId, EffectRole Role, bool Enabled)
{
    internal List<MaterialParameterWrite>? Writes { get; init; }

    public void SetFloat(string name, double value) => Set(name, value);
    public void SetVector(string name, Vector2 value) => Set(name, value);
    public void SetVector(string name, Vector3 value) => Set(name, value);
    public void SetVector(string name, double x, double y) => Set(name, new(x, y));
    public void SetVector(string name, double x, double y, double z) => Set(name, new(x, y, z));
    public void SetVector(string name, double x, double y, double z, double w) => Set(name, new(x, y, z, w));

    /// <summary>Converts a packed 0xAARRGGBB color to normalized RGBA.</summary>
    public void SetColor(string name, uint color) => Set(name,
        new((color >> 16 & 255) / 255d, (color >> 8 & 255) / 255d, (color & 255) / 255d, (color >> 24) / 255d));

    /// <summary>Uses an image or video bound to this component. Guid.Empty clears the texture for this frame.</summary>
    public void SetTexture(string name, Guid assetId) => Set(name, default, assetId);

    private void Set(string name, PropertyValue value, Guid? texture = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var write = new MaterialParameterWrite(EffectId, name, value, texture);
        if (texture is null && !write.FitsShader())
        {
            throw new ArgumentOutOfRangeException(nameof(value));
        }
        var writes = Writes ?? throw new InvalidOperationException(nameof(ComponentInputs.Material));
        if (Enabled)
        {
            writes.Add(write);
        }
    }
}
