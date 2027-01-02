using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;
using SkiaSharp;

namespace NanoVideo.Rendering;

public sealed class MaterialProgram : IDisposable
{
    private readonly MaterialAsset asset;
    private readonly ShaderBackend requested;
    private readonly ShaderResources resources = new();
    private ShaderHistory? scratch;
    private readonly int lastImage = -1;
    private readonly int historyPassCount;
    private bool disposed;
    private readonly List<(int Index, MaterialPass Pass, RuntimeEffectPass Shader)> passes = [];
    private readonly Dictionary<string, MaterialLookup> tables = [];
    private readonly Dictionary<(Guid Owner, string Name), MaterialLookup> overrides = [];
    private readonly Lock gate = new();
    private readonly Dictionary<string, ShaderProperty> properties = [];
    private readonly HashSet<string> textureSlots = [];
    private readonly Dictionary<int, string[]> inputSlots = [];
    public IEnumerable<ShaderProperty> Properties => properties.Values;
    public bool UsesHistory { get; }
    public bool UsesInput { get; }
    public bool UsesInputB { get; }
    public bool UsesTextMap { get; }
    public bool CanScalePreview => passes.Count == 1 && passes[0].Pass.Scale == 1 && !passes[0].Shader.HighPrecision;
    public ShaderBackend? Backend => passes.Count > 0 ? passes[0].Shader.Backend : null;
    internal int LastPassCount { get; private set; }

    public MaterialProgram(MaterialAsset asset, Func<Guid, string> source, ShaderBackend backend = ShaderBackend.Auto)
    {
        this.asset = asset;
        requested = backend;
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
                    backend, highPrecision: i != last, pass.MeshColumns, pass.MeshRows, pass.ElementCount);
                passes.Add((i, pass, shader));
                resources.Add(shader.Uniforms);
                UsesHistory |= shader.UsesHistory && !pass.TransientStorage;
                // Keep every write and its upstream dependencies. The first read of previous_* also allocates storage in the native snapshot.
                if (shader.UsesHistory || shader.Uniforms.Keys.Any(ShaderResources.IsPrevious))
                {
                    historyPassCount = passes.Count;
                }
                UsesInput |= shader.UsesInput && lastImage == -1 && !pass.Inputs.ContainsKey("inputLayer");
                UsesInputB |= shader.UsesInputB && !pass.Inputs.ContainsKey("inputLayerB");
                UsesTextMap |= shader.UsesTextMap;
                if (shader.ProducesImage)
                {
                    lastImage = i;
                }
                if (properties.Keys.Any(name => resources.Source(name, properties[name].Type) != null))
                {
                    throw new InvalidDataException($"{asset.Id}: Pass {i + 1} requires its resource producer first.");
                }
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
                    if (resources.Source(name, property.Type) is not null)
                    {
                        continue;
                    }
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
                // Keep existing project wires. Read only slots declared by this pass so stale textures cannot override new lookup tables.
                var inputs = pass.Inputs.Where(pair => slots.Contains(pair.Key)).ToDictionary();
                UsesInput |= inputs.ContainsValue(-1);
                if (inputs.Values.Any(index => index != -1 && (index >= i ||
                    !passes.Any(previous => previous.Index == index && previous.Shader.ProducesImage))))
                {
                    throw new InvalidDataException($"{asset.Id}: Pass {i + 1}");
                }
                passes[^1] = (i, pass with { Inputs = inputs }, shader);
            }
            UsesInput |= lastImage == -1;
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

    /// <summary>Resolves only active texture slots still sourced from the instance or shared material. Retains old project data for restoration.</summary>
    public IEnumerable<KeyValuePair<string, Guid>> TextureBindings(MaterialInstance? instance = null)
    {
        foreach (var name in textureSlots)
        {
            if ((instance is not null && instance.Textures.TryGetValue(name, out var id) ||
                asset.Textures.TryGetValue(name, out id)) && id != Guid.Empty)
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

        // Keep the latest table per effect and slot. Temporary script instances created every frame share one slot to bound cache growth.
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
        SKSizeI? destination = null, MaterialInstance? instance = null, Guid owner = default, ShaderHistory? history = null,
        ShaderTransfers? transfers = null)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ObjectDisposedException.ThrowIf(canvas.Handle == 0, canvas);
            DrawStages(canvas, size, frame, input, second, parameters, images, progress, energy, motion, tint, bands,
                destination ?? size, instance, owner, history, transfers);
        }
    }

    /// <summary>Advances history and preserves dependencies between passes without copying results to the CPU.</summary>
    public void Advance(SKSizeI size, FrameContext frame, SKImage? input, SKImage? second,
        IReadOnlyDictionary<string, float[]> parameters, IReadOnlyDictionary<string, SKImage> images, ShaderHistory history,
        float progress = 0, float energy = 1, float motion = 1, uint tint = 0xFFFFFFFF, float[]? bands = null,
        MaterialInstance? instance = null, Guid owner = default, ShaderTransfers? transfers = null)
    {
        ArgumentNullException.ThrowIfNull(history);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (UsesHistory)
            {
                DrawStages(null, size, frame, input, second, parameters, images, progress, energy, motion, tint, bands,
                    size, instance, owner, history, transfers);
            }
            else
            {
                LastPassCount = 0;
            }
        }
    }

    private void DrawStages(SKCanvas? canvas, SKSizeI size, FrameContext frame, SKImage? input, SKImage? second,
        IReadOnlyDictionary<string, float[]> parameters, IReadOnlyDictionary<string, SKImage> images,
        float progress, float energy, float motion, uint tint, float[]? bands, SKSizeI destination, MaterialInstance? instance,
        Guid owner, ShaderHistory? history, ShaderTransfers? transfers)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size.Width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size.Height);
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
        // Automatic fallback is available only on first submission, so validate the display chain on the first frame. After warmup, skip only read-only tails without consumers.
        var passCount = canvas is null && (requested != ShaderBackend.Auto || history?.Backend is not null)
            ? historyPassCount : passes.Count;
        using var image = Render();
        LastPassCount = passCount;
        if (canvas is not null && (image ?? input) is { } source)
        {
            LayerPass.Apply(canvas, destination, new() { BlendMode = asset.Blend, Opacity = asset.Opacity }, target =>
                target.DrawImage(source, SKRect.Create(destination.Width, destination.Height),
                    new SKSamplingOptions(SKFilterMode.Linear)));
        }

        SKImage? Render()
        {
            if (passes.Count == 0)
            {
                return null;
            }
            if (passes.Count == 1 && !resources.Any && passes[0].Pass.Inputs.Count == 0)
            {
                return passes[0].Shader.RenderImage(Target(passes[0].Pass), frame, energy, input,
                    motion: motion, tint: tint, bands: bands, inputB: second, progress: progress, values: values,
                    textures: textures, samplers: samplers, transfers: transfers);
            }
            var retained = UsesHistory && history is not null;
            var session = retained ? history! : scratch ??= new();
            return session.Execute(frame.FrameIndex, retained, requested, Record, transfers);
        }

        SKSizeI Target(MaterialPass pass) => new(Math.Max(1, checked((int)Math.Round(size.Width * pass.Scale))),
            Math.Max(1, checked((int)Math.Round(size.Height * pass.Scale))));

        SKImageInfo? Record(ShaderBatch batch, ShaderBackend backend)
        {
            var sourceIndex = -1;
            var readback = canvas is not null ? lastImage : -1;
            RuntimeEffectPass? final = null;
            SKSizeI finalSize = default;
            for (var position = 0; position < passCount; position++)
            {
                var (index, pass, shader) = passes[position];
                var target = Target(pass);
                var sources = new Dictionary<string, int>();
                var bindings = pass.Inputs.Count == 0 ? textures : new Dictionary<string, SKImage>(textures);
                foreach (var (name, previous) in pass.Inputs)
                {
                    if (previous >= 0)
                    {
                        sources.Add(name, previous);
                    }
                    else if (input is not null)
                    {
                        bindings[name] = input;
                    }
                    else
                    {
                        bindings.Remove(name);
                    }
                }
                if (shader.UsesInput && !pass.Inputs.ContainsKey("inputLayer") && sourceIndex >= 0)
                {
                    sources["inputLayer"] = sourceIndex;
                }
                var secondary = pass.Inputs.ContainsKey("inputLayerB") ? input : second;
                shader.RenderImage(target, frame, energy, input, motion: motion, tint: tint, bands: bands, inputB: secondary,
                    progress: progress, values: values, textures: bindings, samplers: samplers,
                    recording: new(batch, backend, index, index == readback, resources, sources,
                        Terminal: position + 1 == passCount));
                if (shader.ProducesImage)
                {
                    sourceIndex = index;
                }
                if (index == readback)
                {
                    final = shader;
                    finalSize = target;
                }
            }
            return final?.CreateTarget(finalSize);
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            scratch?.Dispose();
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
