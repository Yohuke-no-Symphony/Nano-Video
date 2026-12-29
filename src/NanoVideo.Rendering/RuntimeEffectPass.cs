using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;
using SkiaSharp;

namespace NanoVideo.Rendering;

/// <summary>将 HLSL 编译为 SPIR-V，在独立的 Vulkan 目标上绘制后合成到 Skia 画布。</summary>
public sealed class RuntimeEffectPass : IDisposable
{
    private readonly ShaderHandle effect;
    private readonly bool automatic;
    private readonly Lock gate = new();

    public static string SamplerMode(string nameOrMode) => SamplerCode(nameOrMode) switch
    {
        1 => "Point Clamp",
        2 => "Linear Repeat",
        3 => "Point Repeat",
        4 => "Linear Mirror",
        5 => "Point Mirror",
        _ => "Linear Clamp"
    };

    private static int SamplerCode(string nameOrMode)
    {
        bool Has(string value) => nameOrMode.Contains(value, StringComparison.OrdinalIgnoreCase);
        var filter = Has("point") || Has("nearest") ? 1 : 0;
        var wrap = Has("mirror") ? 4 : Has("repeat") || Has("wrap") ? 2 : 0;
        return filter | wrap;
    }

    public RuntimeEffectPass(string source, string pixelEntry = "PSMain", string? vertexEntry = null,
        string? computeEntry = null, ShaderBackend backend = ShaderBackend.Auto, bool highPrecision = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        effect = ShaderNative.Create();
        if (effect.IsInvalid)
        {
            throw new OutOfMemoryException();
        }
        try
        {
            automatic = backend == ShaderBackend.Auto;
            Backend = backend;
            IsCompute = HlslCompiler.Compile(effect, source, pixelEntry, vertexEntry, computeEntry);
            HighPrecision = highPrecision || IsCompute;
            if (highPrecision)
            {
                ShaderNative.EnableHighPrecision(effect);
            }
            var fields = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var field in ShaderNative.Fields(effect).Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = field.Split(' ');
                var name = parts[0];
                var type = parts[1];
                var valid = name switch
                {
                    "inputLayer" or "inputLayerB" or "spectrum" or "score" => type == "Texture2D",
                    "outputLayer" => type == "RWTexture2D",
                    "resolution" or "anchor" => type == "float2",
                    "tint" => type == "float4",
                    "time" or "energy" or "motion" or "progress" or "chapterTime" or "chapterProgress" or
                        "clipTime" or "sourceTime" => type == "float",
                    "chapter" or "bandCount" => type is "float" or "int" or "uint",
                    "input" or "inputB" or "series" or "layer" => false,
                    _ => true
                };
                if (!valid || fields.TryGetValue(name, out var previous) && previous != type)
                {
                    throw new ArgumentException($"HLSL {type} {name}", nameof(source));
                }
                fields[name] = type;
            }
            Uniforms = fields.AsReadOnly();
            VectorUniforms = fields.Where(p => p.Value == "float2" && p.Key is not ("resolution" or "anchor"))
                .Select(p => p.Key).ToArray();
        }
        catch
        {
            effect.Dispose();
            throw;
        }
    }

    public bool UsesInput => Uniforms.ContainsKey("inputLayer");
    public bool UsesInputB => Uniforms.ContainsKey("inputLayerB");
    public bool IsCompute { get; }
    public bool HighPrecision { get; }
    public ShaderBackend Backend { get; private set; }
    public string? FallbackReason { get; private set; }
    public IReadOnlyDictionary<string, string> Uniforms { get; }
    public IReadOnlyList<string> VectorUniforms { get; }

    public void Draw(SKCanvas canvas, SKSizeI size, FrameContext frame, float energy, SKImage? input = null,
        SKImage? score = null, float motion = 1, uint tint = 0xFFFFFFFF, float[]? bands = null,
        SKImage? inputB = null, float progress = 0, IReadOnlyDictionary<string, Vector2>? vectors = null,
        IReadOnlyDictionary<string, float[]>? values = null, IReadOnlyDictionary<string, SKImage>? textures = null,
        IReadOnlyDictionary<string, string>? samplers = null, SKSizeI? destination = null)
    {
        ObjectDisposedException.ThrowIf(canvas.Handle == 0, canvas);
        using var result = RenderImage(size, frame, energy, input, score, motion, tint, bands, inputB, progress,
            vectors, values, textures, samplers);
        if (destination is { } logical && logical != size)
        {
            canvas.DrawImage(result, SKRect.Create(logical.Width, logical.Height), new SKSamplingOptions(SKFilterMode.Linear));
        }
        else
        {
            canvas.DrawImage(result, 0, 0);
        }
    }

    internal SKImage RenderImage(SKSizeI size, FrameContext frame, float energy, SKImage? input = null,
        SKImage? score = null, float motion = 1, uint tint = 0xFFFFFFFF, float[]? bands = null,
        SKImage? inputB = null, float progress = 0, IReadOnlyDictionary<string, Vector2>? vectors = null,
        IReadOnlyDictionary<string, float[]>? values = null, IReadOnlyDictionary<string, SKImage>? textures = null,
        IReadOnlyDictionary<string, string>? samplers = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size.Width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size.Height);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(effect.IsClosed, this);
            List<(SKImage? Source, IDisposable Storage)> images = [];
            try
            {
                foreach (var (name, type) in Uniforms)
                {
                    if (type == "Texture2D")
                    {
                        if (name == "spectrum")
                        {
                            var strip = Spectrum(bands ?? []);
                            images.Add((null, strip));
                            ShaderNative.SetImage(effect, name, strip.GetPixels(), strip.Width, 1, 0);
                            continue;
                        }
                        var image = name switch
                        {
                            "inputLayer" => input,
                            "inputLayerB" => inputB,
                            "score" => score ?? throw new ArgumentNullException(nameof(score)),
                            _ => textures?.GetValueOrDefault(name)
                        };
                        BindTexture(name, image, images);
                    }
                    else if (type.StartsWith("StructuredBuffer<", StringComparison.Ordinal))
                    {
                        var data = values?.GetValueOrDefault(name) ?? [];
                        if (ShaderNative.SetBuffer(effect, name, data, data.Length) == 0)
                        {
                            throw new ArgumentException(ShaderNative.Error(effect), nameof(values));
                        }
                    }
                    else if (type == "SamplerState")
                    {
                        ShaderNative.SetSampler(effect, name, SamplerCode(samplers?.GetValueOrDefault(name) ?? name));
                    }
                    else if (type != "RWTexture2D")
                    {
                        switch (name)
                        {
                            case "progress": Set(name, [progress]); break;
                            case "time": Set(name, [(float)frame.TimeSeconds]); break;
                            case "chapter": Set(name, [frame.Chapter.Index]); break;
                            case "chapterTime": Set(name, [(float)frame.Chapter.ElapsedSeconds]); break;
                            case "chapterProgress": Set(name, [(float)frame.Chapter.Progress]); break;
                            case "clipTime": Set(name, [(float)frame.ClipSeconds]); break;
                            case "sourceTime": Set(name, [(float)frame.ClipSourceSeconds]); break;
                            case "anchor": Set(name, [frame.Anchor.X, frame.Anchor.Y]); break;
                            case "resolution": Set(name, [size.Width, size.Height]); break;
                            case "energy": Set(name, [energy]); break;
                            case "motion": Set(name, [motion]); break;
                            case "bandCount": Set(name, [bands?.Length ?? 0]); break;
                            case "tint":
                                Set(name, [(tint >> 16 & 255) / 255f, (tint >> 8 & 255) / 255f,
                                    (tint & 255) / 255f, (tint >> 24) / 255f]);
                                break;
                            default:
                                if (type == "float2" && vectors?.TryGetValue(name, out var vector) == true)
                                {
                                    Set(name, [(float)vector.X, (float)vector.Y]);
                                }
                                else
                                {
                                    Set(name, values?.GetValueOrDefault(name) ?? []);
                                }
                                break;
                        }
                    }
                }
                using var output = new SKBitmap(size.Width, size.Height,
                    HighPrecision ? SKColorType.RgbaF32 : SKColorType.Rgba8888, SKAlphaType.Premul);
                Render(output);
                output.SetImmutable();
                return SKImage.FromBitmap(output) ?? throw new InvalidOperationException(LanguageCatalog.Get("RenderShaderFailed"));
            }
            finally
            {
                foreach (var image in images)
                {
                    image.Storage.Dispose();
                    GC.KeepAlive(image.Source);
                }
            }
        }
    }

    private void Set(string name, ReadOnlySpan<float> values)
    {
        foreach (var value in values)
        {
            if (!float.IsFinite(value))
            {
                throw new ArgumentOutOfRangeException(nameof(values), LanguageCatalog.Format("ScriptInputOutsideRange", name));
            }
        }
        ShaderNative.SetValue(effect, name, values, values.Length);
    }

    private void Render(SKBitmap output)
    {
        if (automatic && Backend != ShaderBackend.Cpu)
        {
            try
            {
                RenderOn(ShaderBackend.Gpu, output);
                Backend = ShaderBackend.Gpu;
                return;
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or InvalidOperationException)
            {
                ShaderNative.Reset(effect);
                FallbackReason = ex.Message;
                Backend = ShaderBackend.Cpu;
            }
        }
        RenderOn(Backend, output);
    }

    private void RenderOn(ShaderBackend backend, SKBitmap output)
    {
        if (ShaderNative.Draw(effect, ShaderNative.Driver(backend), output.Width, output.Height, output.GetPixels()) == 0)
        {
            throw new InvalidOperationException($"{backend} HLSL: {ShaderNative.Error(effect)}");
        }
    }

    private void BindTexture(string name, SKImage? image, List<(SKImage? Source, IDisposable Storage)> images)
    {
        if (image is null)
        {
            ShaderNative.SetImage(effect, name, 0, 1, 1, 0);
            return;
        }
        ObjectDisposedException.ThrowIf(image.Handle == 0, image);
        var floating = image.ColorType == SKColorType.RgbaF32;
        var type = floating ? SKColorType.RgbaF32 : SKColorType.Rgba8888;
        var alpha = name == "score" ? image.AlphaType : SKAlphaType.Premul;
        // Keep both the pixmap and its owner alive until Vulkan has finished reading the pixels.
        if (image.ColorType == type && image.AlphaType == alpha && image.PeekPixels() is { } pixels)
        {
            if (pixels.RowBytes == pixels.Info.RowBytes && pixels.GetPixels() != 0)
            {
                images.Add((image, pixels));
                ShaderNative.SetImage(effect, name, pixels.GetPixels(), image.Width, image.Height, floating ? 1 : 0);
                return;
            }
            pixels.Dispose();
        }
        var bitmap = new SKBitmap(image.Width, image.Height, type, alpha);
        images.Add((null, bitmap));
        if (!image.ReadPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0))
        {
            throw new InvalidOperationException(LanguageCatalog.Get("RenderShaderFailed"));
        }
        ShaderNative.SetImage(effect, name, bitmap.GetPixels(), image.Width, image.Height, floating ? 1 : 0);
    }

    private static SKBitmap Spectrum(float[] bands)
    {
        var row = new SKBitmap(Math.Max(1, bands.Length), 1, SKColorType.Rgba8888, SKAlphaType.Opaque);
        row.Erase(SKColors.Black);
        for (var i = 0; i < bands.Length; i++)
        {
            var value = (byte)Math.Round(Math.Clamp(bands[i], 0, 1) * 255);
            row.SetPixel(i, 0, new SKColor(value, value, value));
        }
        return row;
    }

    public void Dispose()
    {
        lock (gate)
        {
            effect.Dispose();
        }
    }
}
