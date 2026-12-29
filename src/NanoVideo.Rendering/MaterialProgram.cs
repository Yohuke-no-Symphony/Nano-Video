using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;
using SkiaSharp;

namespace NanoVideo.Rendering;

public sealed class MaterialProgram : IDisposable
{
    private readonly MaterialAsset asset;
    private bool disposed;
    private readonly List<(int Index, MaterialPass Pass, RuntimeEffectPass Shader)> passes = [];
    private readonly Dictionary<string, MaterialLookup> tables = [];
    private readonly Dictionary<(Guid Owner, string Name), MaterialLookup> overrides = [];
    private readonly Lock gate = new();
    private readonly Dictionary<string, ShaderProperty> properties = [];
    private readonly HashSet<string> textureSlots = [];
    private readonly Dictionary<int, string[]> inputSlots = [];
    public IEnumerable<ShaderProperty> Properties => properties.Values;
    public bool CanScalePreview => passes.Count == 1 && passes[0].Pass.Scale == 1 && !passes[0].Shader.HighPrecision;
    public ShaderBackend? Backend => passes.Count > 0 ? passes[^1].Shader.Backend : null;

    public MaterialProgram(MaterialAsset asset, Func<Guid, string> source, ShaderBackend backend = ShaderBackend.Auto)
    {
        this.asset = asset;
        var stages = asset.Stages();
        var defines = DefineKeywords(asset.Keywords);
        var last = Array.FindLastIndex(stages, asset.IsEnabled);
        var declared = new Dictionary<string, int>();
        try
        {
            for (var i = 0; i <= last; i++)
            {
                var pass = stages[i];
                if (!asset.IsEnabled(pass))
                {
                    continue;
                }
                if (!(pass.Scale > 0) || !double.IsFinite(pass.Scale))
                {
                    throw new InvalidDataException($"{asset.Id}: Pass {i + 1}");
                }
                var text = defines + source(pass.ShaderId == Guid.Empty ? asset.ShaderId : pass.ShaderId);
                var shader = new RuntimeEffectPass(text, pass.PixelEntry, pass.VertexEntry, pass.ComputeEntry,
                    backend, highPrecision: i != last);
                passes.Add((i, pass, shader));
                var slots = new List<string>();
                if (shader.UsesInput)
                {
                    slots.Add("inputLayer");
                }
                if (shader.UsesInputB)
                {
                    slots.Add("inputLayerB");
                }
                foreach (var property in ShaderProperty.Reflect(text, shader))
                {
                    var name = property.Name;
                    if (properties.TryGetValue(name, out var previous))
                    {
                        if (Kind(previous) != Kind(property))
                        {
                            throw new InvalidDataException(LanguageCatalog.Format("MaterialPassPropertyConflict",
                                name, declared[name] + 1, Kind(previous), i + 1, Kind(property)));
                        }
                    }
                    else
                    {
                        properties.Add(name, property);
                        declared.Add(name, i);
                    }
                    if (property.IsTextureSlot)
                    {
                        slots.Add(name);
                        if (!pass.Inputs.ContainsKey(name))
                        {
                            textureSlots.Add(name);
                        }
                    }
                }
                inputSlots[i] = slots.ToArray();
                // 保留工程中的旧连线。只读取当前 Pass 实际声明的槽，避免旧纹理覆盖新的查找表。
                var inputs = pass.Inputs.Where(pair => slots.Contains(pair.Key)).ToDictionary();
                if (inputs.Values.Any(index => index != -1 && (index >= i || !inputSlots.ContainsKey(index))))
                {
                    throw new InvalidDataException($"{asset.Id}: Pass {i + 1}");
                }
                passes[^1] = (i, pass with { Inputs = inputs }, shader);
            }
            foreach (var item in properties.Values.Where(p => p.Type == "Texture2D" && !p.IsTextureSlot))
            {
                var colors = item.Widget == "gradient"
                    ? asset.Gradients.GetValueOrDefault(item.Name) ?? [0xFF000000, 0xFFFFFFFF] : null;
                tables[item.Name] = new(item.Name, colors, colors is null ? asset.Curves.GetValueOrDefault(item.Name) : null);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private static string Kind(ShaderProperty field) =>
        field.Type == "Texture2D" && !field.IsTextureSlot ? $"Texture2D @{field.Widget}" : field.Type;

    public IReadOnlyList<string> InputSlots(int passIndex) => inputSlots.GetValueOrDefault(passIndex, []);

    public bool UsesTexture(string name) => textureSlots.Contains(name);

    public bool AcceptsValue(string name, int components) =>
        properties.TryGetValue(name, out var property) && property.AcceptsValue(components);

    public bool IsNumeric(string name) => properties.TryGetValue(name, out var property) && property.IsNumeric;

    public bool AcceptsNumeric(string name, int channels) =>
        properties.TryGetValue(name, out var property) && property.IsNumeric && property.AcceptsValue(channels);

    /// <summary>只解析仍从实例或共享材质取图的活动纹理槽。工程保留旧数据以备用户恢复。</summary>
    public IEnumerable<KeyValuePair<string, Guid>> TextureBindings(MaterialInstance? instance = null)
    {
        foreach (var name in textureSlots)
        {
            if (instance is not null && instance.Textures.TryGetValue(name, out var id) ||
                asset.Textures.TryGetValue(name, out id))
            {
                yield return new(name, id);
            }
        }
    }

    public static string DefineKeywords(string[] keywords)
    {
        if (keywords.Length == 0)
        {
            return "";
        }
        var defines = string.Concat(keywords.Distinct().Select(keyword =>
            System.Text.RegularExpressions.Regex.IsMatch(keyword, @"\A[A-Za-z_]\w*\z")
                ? $"#define {keyword} 1\n" : throw new InvalidDataException(keyword)));
        return defines + "#line 1\n";
    }

    private SKImage Lookup(string name, MaterialInstance? instance, Guid owner)
    {
        var gradient = properties[name].Widget == "gradient";
        var colors = gradient ? instance?.Gradients?.GetValueOrDefault(name) : null;
        var keys = gradient ? null : instance?.Curves?.GetValueOrDefault(name);
        if (colors is null && keys is null)
        {
            return tables[name].Image;
        }

        // 保留每个效果和槽的最近一张表。脚本逐帧创建的临时实例共用单个槽，避免缓存持续增长。
        var key = (owner, name);
        if (overrides.TryGetValue(key, out var saved) && saved.Matches(colors, keys))
        {
            return saved.Image;
        }
        var next = new MaterialLookup(name, colors, keys);
        saved?.Dispose();
        overrides[key] = next;
        return next.Image;
    }

    private Dictionary<string, string> Samplers(MaterialInstance? instance)
    {
        if (instance?.Samplers is not { Count: > 0 } local)
        {
            return asset.Samplers;
        }
        var result = new Dictionary<string, string>(asset.Samplers);
        foreach (var (name, mode) in local)
        {
            result[name] = mode;
        }
        return result;
    }

    public void Draw(SKCanvas canvas, SKSizeI size, FrameContext frame, SKImage? input, SKImage? second,
        IReadOnlyDictionary<string, float[]> parameters, IReadOnlyDictionary<string, SKImage> images,
        float progress = 0, float energy = 1, float motion = 1, uint tint = 0xFFFFFFFF, float[]? bands = null,
        SKSizeI? destination = null, MaterialInstance? instance = null, Guid owner = default)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            DrawStages(canvas, size, frame, input, second, parameters, images, progress, energy, motion, tint, bands,
                destination ?? size, instance, owner);
        }
    }

    private void DrawStages(SKCanvas canvas, SKSizeI size, FrameContext frame, SKImage? input, SKImage? second,
        IReadOnlyDictionary<string, float[]> parameters, IReadOnlyDictionary<string, SKImage> images,
        float progress, float energy, float motion, uint tint, float[]? bands, SKSizeI destination, MaterialInstance? instance, Guid owner)
    {
        Dictionary<int, SKImage> outputs = [];
        var source = input;
        var samplers = Samplers(instance);
        var textures = new Dictionary<string, SKImage>(images);
        foreach (var name in tables.Keys)
        {
            textures[name] = Lookup(name, instance, owner);
        }
        var values = properties.ToDictionary(p => p.Key, p => p.Value.Defaults);
        foreach (var pair in asset.Values.Concat(parameters))
        {
            if (AcceptsValue(pair.Key, pair.Value.Length))
            {
                values[pair.Key] = pair.Value;
            }
        }
        try
        {
            foreach (var (index, pass, shader) in passes)
            {
                var target = new SKSizeI(Math.Max(1, checked((int)Math.Round(size.Width * pass.Scale))),
                    Math.Max(1, checked((int)Math.Round(size.Height * pass.Scale))));
                var bindings = pass.Inputs.Count == 0 ? textures : new Dictionary<string, SKImage>(textures);
                foreach (var (name, previous) in pass.Inputs)
                {
                    if ((previous < 0 ? input : outputs[previous]) is { } picture)
                    {
                        bindings[name] = picture;
                    }
                    else
                    {
                        bindings.Remove(name);
                    }
                }
                var primary = pass.Inputs.ContainsKey("inputLayer") ? bindings.GetValueOrDefault("inputLayer") : source;
                var secondary = pass.Inputs.ContainsKey("inputLayerB") ? bindings.GetValueOrDefault("inputLayerB") : second;
                source = outputs[index] = shader.RenderImage(target, frame, energy, primary,
                    motion: motion, tint: tint, bands: bands, inputB: secondary,
                    progress: progress, values: values, textures: bindings, samplers: samplers);
            }
            if (source is not null)
            {
                LayerPass.Apply(canvas, destination, new() { BlendMode = asset.Blend, Opacity = asset.Opacity }, target =>
                    target.DrawImage(source, SKRect.Create(destination.Width, destination.Height),
                        new SKSamplingOptions(SKFilterMode.Linear)));
            }
        }
        finally
        {
            foreach (var image in outputs.Values)
            {
                image.Dispose();
            }
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            foreach (var stage in passes)
            {
                stage.Shader.Dispose();
            }
            foreach (var image in tables.Values)
            {
                image.Dispose();
            }
            foreach (var item in overrides.Values)
            {
                item.Dispose();
            }
            overrides.Clear();
            tables.Clear();
            passes.Clear();
        }
    }
}
