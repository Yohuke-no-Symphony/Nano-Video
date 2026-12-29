namespace NanoVideo.Core.Projects;

public sealed record MaterialInstance(Guid MaterialId)
{
    public Dictionary<string, float[]> Values { get; init; } = [];
    public Dictionary<string, Guid> Textures { get; init; } = [];

    public void SetFloat(string name, float value) => Values[name] = [value];
    public void SetVector(string name, Vector2 value) => Values[name] = [(float)value.X, (float)value.Y];
    public void SetVector(string name, params float[] values) => Values[name] = [.. values];
    public void SetColor(string name, uint color) => Values[name] =
        [(color >> 16 & 255) / 255f, (color >> 8 & 255) / 255f, (color & 255) / 255f, (color >> 24) / 255f];
    public void SetTexture(string name, Guid id) => Textures[name] = id;
}
