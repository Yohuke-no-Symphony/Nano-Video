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
    private readonly Dictionary<string, SKImage> tables = [];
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
                tables[item.Name] = MakeTable(item);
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

    private SKImage MakeTable(ShaderProperty property)
    {
        const int WIDTH = 256;
        using var bitmap = new SKBitmap(WIDTH, 1, SKColorType.Rgba8888, SKAlphaType.Premul);
        if (property.Widget == "gradient")
        {
            var colors = asset.Gradients.GetValueOrDefault(property.Name) ?? [0xFF000000, 0xFFFFFFFF];
            if (colors.Length < 2)
            {
                throw new InvalidDataException(property.Name);
            }
            using var canvas = new SKCanvas(bitmap);
            using var shader = SKShader.CreateLinearGradient(new(.5f, 0), new(WIDTH - .5f, 0),
                colors.Select(c => new SKColor(c)).ToArray(), SKShaderTileMode.Clamp);
            using var paint = new SKPaint { Shader = shader };
            canvas.DrawPaint(paint);
        }
        else
        {
            var curve = new AnimationCurve(property.Name, asset.Curves.GetValueOrDefault(property.Name) ?? [new(0, 0), new(1, 1)]);
            if (curve.Keys.Length == 0 || curve.Keys.Any(k => !k.IsValid || k.IsVector) ||
                curve.Keys.Zip(curve.Keys.Skip(1)).Any(pair => pair.First.Time >= pair.Second.Time))
            {
                throw new InvalidDataException(property.Name);
            }
            for (var i = 0; i < WIDTH; i++)
            {
                var value = (byte)Math.Round(Math.Clamp(curve.Evaluate(i / (WIDTH - 1d)), 0, 1) * 255);
                bitmap.SetPixel(i, 0, new(value, value, value));
            }
        }
        bitmap.SetImmutable();
        return SKImage.FromBitmap(bitmap);
    }

    public void Draw(SKCanvas canvas, SKSizeI size, FrameContext frame, SKImage? input, SKImage? second,
        IReadOnlyDictionary<string, float[]> parameters, IReadOnlyDictionary<string, SKImage> images,
        float progress = 0, float energy = 1, float motion = 1, uint tint = 0xFFFFFFFF, float[]? bands = null,
        SKSizeI? destination = null)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            DrawStages(canvas, size, frame, input, second, parameters, images, progress, energy, motion, tint, bands,
                destination ?? size);
        }
    }

    private void DrawStages(SKCanvas canvas, SKSizeI size, FrameContext frame, SKImage? input, SKImage? second,
        IReadOnlyDictionary<string, float[]> parameters, IReadOnlyDictionary<string, SKImage> images,
        float progress, float energy, float motion, uint tint, float[]? bands, SKSizeI destination)
    {
        Dictionary<int, SKImage> outputs = [];
        var source = input;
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
                var bindings = new Dictionary<string, SKImage>(tables);
                foreach (var pair in images)
                {
                    bindings[pair.Key] = pair.Value;
                }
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
                    progress: progress, values: values, textures: bindings, samplers: asset.Samplers);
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
            tables.Clear();
            passes.Clear();
        }
    }
}
