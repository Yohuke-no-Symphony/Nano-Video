using System.Text.Json;
using System.Text.Json.Serialization;

namespace NanoVideo.Core.Projects;

public sealed record MaterialInstance(Guid MaterialId) : IJsonOnDeserialized
{
    public Dictionary<string, float[]> Values { get; init; } = [];
    public Dictionary<string, Guid> Textures { get; init; } = [];

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? Samplers { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, uint[]>? Gradients { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, Keyframe[]>? Curves { get; set; }

    public void SetFloat(string name, float value) => Values[name] = [value];
    public void SetVector(string name, Vector2 value) => Values[name] = [(float)value.X, (float)value.Y];
    public void SetVector(string name, Vector3 value) => Values[name] = new PropertyValue(value).ToFloats();
    public void SetVector(string name, params float[] values) => Values[name] = [.. values];
    public void SetColor(string name, uint color) => Values[name] =
        [(color >> 16 & 255) / 255f, (color >> 8 & 255) / 255f, (color & 255) / 255f, (color >> 24) / 255f];
    public void SetTexture(string name, Guid id) => Textures[name] = id;
    public void SetSampler(string name, string mode) => (Samplers ??= [])[name] = mode;
    public void SetGradient(string name, params uint[] colors) => (Gradients ??= [])[name] = [.. colors];
    public void SetCurve(string name, params Keyframe[] keys) => (Curves ??= [])[name] = [.. keys];

    public MaterialInstance Copy(Func<Guid, Guid>? map = null) => new(map?.Invoke(MaterialId) ?? MaterialId)
    {
        Values = Values.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray()),
        Textures = Textures.ToDictionary(pair => pair.Key, pair => map?.Invoke(pair.Value) ?? pair.Value),
        Samplers = Samplers is null ? null : new(Samplers),
        Gradients = Gradients?.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray()),
        Curves = Curves?.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray())
    };

    void IJsonOnDeserialized.OnDeserialized()
    {
        if (Values is null || Values.Values.Any(values => values is null) || Textures is null ||
            Samplers?.Values.Any(mode => mode is null) == true || Gradients?.Values.Any(colors => colors is null) == true ||
            Curves?.Values.Any(keys => keys is null || keys.Any(key => key is null)) == true)
        {
            throw new JsonException(nameof(MaterialInstance));
        }
    }
}
