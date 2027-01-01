using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;
using SkiaSharp;

namespace NanoVideo.Rendering;

/// <summary>Compiles HLSL to SPIR-V, renders to an independent Vulkan target and composites the result onto a Skia canvas.</summary>
public sealed class RuntimeEffectPass : IDisposable
{
    private readonly ShaderHandle effect;
    private readonly bool automatic;
    private readonly ShaderResources resources = new();
    private ShaderHistory? scratch;
    private const long INPUT_CACHE_BYTES = 32L * 1024 * 1024;
    private SKImageInfo? lastConversion;
    private SKBitmap? inputStaging;
    private readonly Dictionary<string, (WeakReference<SKImage> Image, ulong Version)> inputs = [];
    private readonly int elementCount;
    private int instances = 1;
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
        string? computeEntry = null, ShaderBackend backend = ShaderBackend.Auto, bool highPrecision = false,
        int meshColumns = 0, int meshRows = 0, int elementCount = 0, bool blendInstances = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentOutOfRangeException.ThrowIfNegative(meshColumns);
        ArgumentOutOfRangeException.ThrowIfNegative(meshRows);
        ArgumentOutOfRangeException.ThrowIfNegative(elementCount);
        this.elementCount = elementCount;
        effect = ShaderNative.Create();
        if (effect.IsInvalid)
        {
            throw new OutOfMemoryException();
        }
        try
        {
            automatic = backend == ShaderBackend.Auto;
            Backend = backend;
            IsCompute = HlslCompiler.Compile(effect, source, pixelEntry, vertexEntry, computeEntry, meshColumns > 0);
            if ((meshColumns != 0 || meshRows != 0 || elementCount != 0 || blendInstances) &&
                ShaderNative.Configure(effect, meshColumns, meshRows, elementCount, blendInstances ? 1 : 0) == 0)
            {
                throw new ArgumentException(ShaderNative.Error(effect), nameof(source));
            }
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
                    "chapter" or "bandCount" or "elementCount" => type is "float" or "int" or "uint",
                    "input" or "inputB" or "series" or "layer" => false,
                    _ => TextTimingShader.FieldType(name) is not { } expected || expected == type
                };
                if (!valid || fields.TryGetValue(name, out var previous) && previous != type)
                {
                    throw new ArgumentException($"HLSL {type} {name}", nameof(source));
                }
                fields[name] = type;
            }
            Uniforms = fields.AsReadOnly();
            resources.Add(Uniforms);
            foreach (var (name, type) in Uniforms)
            {
                _ = resources.Source(name, type);
            }
            VectorUniforms = fields.Where(p => p.Value == "float2" && p.Key is not ("resolution" or "anchor" or "nv_cueMapSize"))
                .Select(p => p.Key).ToArray();
        }
        catch
        {
            effect.Dispose();
            throw;
        }
    }

    public bool UsesInput => Uniforms.ContainsKey("inputLayer");
    public bool UsesTextMap => Uniforms.ContainsKey("nv_cueMap");
    public bool UsesInputB => Uniforms.ContainsKey("inputLayerB");
    public bool IsCompute { get; }
    public bool UsesHistory => resources.Any;
    public bool ProducesImage => !IsCompute || Uniforms.ContainsKey("outputLayer");
    public bool HighPrecision { get; }
    public ShaderBackend Backend { get; private set; }
    public string? FallbackReason { get; private set; }
    internal long LastMappedInputBytes { get; private set; }
    public IReadOnlyDictionary<string, string> Uniforms { get; }
    public IReadOnlyList<string> VectorUniforms { get; }

    public void Draw(SKCanvas canvas, SKSizeI size, FrameContext frame, float energy, SKImage? input = null,
        SKImage? score = null, float motion = 1, uint tint = 0xFFFFFFFF, float[]? bands = null,
        SKImage? inputB = null, float progress = 0, IReadOnlyDictionary<string, Vector2>? vectors = null,
        IReadOnlyDictionary<string, float[]>? values = null, IReadOnlyDictionary<string, SKImage>? textures = null,
        IReadOnlyDictionary<string, string>? samplers = null, SKSizeI? destination = null, int instanceCount = 1,
        ShaderHistory? history = null, ShaderTransfers? transfers = null)
    {
        ObjectDisposedException.ThrowIf(canvas.Handle == 0, canvas);
        using var output = Run();
        var result = output ?? input;
        if (result is null)
        {
            return;
        }
        if (destination is { } logical && logical != size)
        {
            canvas.DrawImage(result, SKRect.Create(logical.Width, logical.Height), new SKSamplingOptions(SKFilterMode.Linear));
        }
        else
        {
            canvas.DrawImage(result, 0, 0);
        }

        SKImage? Run()
        {
            if (!UsesHistory)
            {
                return RenderImage(size, frame, energy, input, score, motion, tint, bands, inputB, progress,
                    vectors, values, textures, samplers, instanceCount, transfers: transfers);
            }
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(effect.IsClosed, this);
                var storage = history ?? (scratch ??= new());
                var output = storage.Execute(frame.FrameIndex, history is not null, automatic ? ShaderBackend.Auto : Backend,
                    (batch, backend) =>
                    {
                        RenderImage(size, frame, energy, input, score, motion, tint, bands, inputB, progress,
                            vectors, values, textures, samplers, instanceCount, new(batch, backend, 0, ProducesImage, resources));
                        return ProducesImage ? CreateTarget(size) : null;
                    }, transfers);
                FallbackReason = storage.FallbackReason;
                return output;
            }
        }
    }

    internal SKImageInfo CreateTarget(SKSizeI size) => new(size.Width, size.Height,
        HighPrecision ? SKColorType.RgbaF32 : SKColorType.Rgba8888, SKAlphaType.Premul);

    public void Advance(SKSizeI size, FrameContext frame, float energy, ShaderHistory history,
        SKImage? input = null, SKImage? score = null, float motion = 1, uint tint = 0xFFFFFFFF, float[]? bands = null,
        SKImage? inputB = null, float progress = 0, IReadOnlyDictionary<string, Vector2>? vectors = null,
        IReadOnlyDictionary<string, float[]>? values = null, IReadOnlyDictionary<string, SKImage>? textures = null,
        IReadOnlyDictionary<string, string>? samplers = null, ShaderTransfers? transfers = null)
    {
        ArgumentNullException.ThrowIfNull(history);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(effect.IsClosed, this);
            if (!UsesHistory)
            {
                return;
            }
            history.Execute(frame.FrameIndex, true, automatic ? ShaderBackend.Auto : Backend, (batch, backend) =>
            {
                RenderImage(size, frame, energy, input, score, motion, tint, bands, inputB, progress, vectors, values,
                    textures, samplers, recording: new(batch, backend, 0, false, resources));
                return null;
            }, transfers);
            FallbackReason = history.FallbackReason;
        }
    }

    internal SKImage? RenderImage(SKSizeI size, FrameContext frame, float energy, SKImage? input = null,
        SKImage? score = null, float motion = 1, uint tint = 0xFFFFFFFF, float[]? bands = null,
        SKImage? inputB = null, float progress = 0, IReadOnlyDictionary<string, Vector2>? vectors = null,
        IReadOnlyDictionary<string, float[]>? values = null, IReadOnlyDictionary<string, SKImage>? textures = null,
        IReadOnlyDictionary<string, string>? samplers = null, int instanceCount = 1, ShaderRecording? recording = null,
        ShaderTransfers? transfers = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size.Width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size.Height);
        ArgumentOutOfRangeException.ThrowIfNegative(instanceCount);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(effect.IsClosed, this);
            // Route a single stage through the same interop transaction as a multi-pass
            // material. An automatic retry must rebind any GPU inputs for SwiftShader.
            if (recording is null && GpuRenderSession.Current is not null)
            {
                var storage = scratch ??= new();
                var output = storage.Execute(frame.FrameIndex, false, automatic ? ShaderBackend.Auto : Backend,
                    (batch, backend) =>
                    {
                        RenderImage(size, frame, energy, input, score, motion, tint, bands, inputB, progress,
                            vectors, values, textures, samplers, instanceCount, new(batch, backend, 0, ProducesImage, resources));
                        return ProducesImage ? CreateTarget(size) : null;
                    }, transfers);
                FallbackReason = storage.FallbackReason;
                return output;
            }
            if (instanceCount != instances)
            {
                if (IsCompute)
                {
                    throw new ArgumentException(nameof(instanceCount));
                }
                ShaderNative.SetInstances(effect, instanceCount);
                instances = instanceCount;
            }
            List<(SKImage? Source, IDisposable Storage)> images = [];
            SKImageInfo? conversion = null;
            LastMappedInputBytes = 0;
            // Single-pass fallback can destroy the pipeline without rebinding. Keep independent input storage.
            var driver = recording is not null ? ShaderNative.Driver(recording.Backend) :
                automatic ? 0 : ShaderNative.Driver(Backend);
            try
            {
                foreach (var (name, type) in Uniforms)
                {
                    if (recording?.Resources.Source(name, type) is { } source)
                    {
                        ShaderNative.BindResource(effect, name, source);
                    }
                    else if (recording?.Targets?.TryGetValue(name, out var previous) == true)
                    {
                        ShaderNative.BindResource(effect, name, previous);
                    }
                    else if (type == "Texture2D")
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
                        if (image is null || recording is null || !recording.Batch.TrySample(recording.Index, name, image))
                        {
                            // A different GPU adapter may replace the previous pass's staging buffer.
                            BindTexture(name, image, images, GpuRenderSession.Current is null ? driver : 0, ref conversion);
                        }
                    }
                    else if (type.StartsWith("StructuredBuffer<", StringComparison.Ordinal))
                    {
                        var data = name == "nv_cueData" ? TextTimingShader.CueData(frame.Text) : values?.GetValueOrDefault(name) ?? [];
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
                            case "nv_textTime": Set(name, [(float)(frame.Text?.Time ?? 0)]); break;
                            case "nv_textStep": Set(name, [(float)((frame.EndSeconds - frame.TimeSeconds) * (frame.Text?.Speed ?? 0))]); break;
                            case "nv_cueCount": Set(name, [frame.Text?.Cues.Length ?? 0]); break;
                            case "nv_cueIndex": Set(name, [frame.Text?.ActiveIndex ?? -1]); break;
                            case "nv_cueProgress": Set(name, [(float)(frame.Text?.Progress ?? 0)]); break;
                            case "nv_cueStart": Set(name, [(float)(frame.Text?.Current?.StartSeconds ?? 0)]); break;
                            case "nv_cueEnd": Set(name, [(float)(frame.Text?.Current?.EndSeconds ?? 0)]); break;
                            case "nv_cueActive": Set(name, [frame.Text?.Current is null ? 0 : 1]); break;
                            case "nv_cueGap": Set(name, [frame.Text is { Current: null, Cues.IsEmpty: false } ? 1 : 0]); break;
                            case "nv_cueStarted": case "nv_cueEnded":
                                Set(name, [frame.Text?.Crossed(frame.EndSeconds - frame.TimeSeconds, name == "nv_cueEnded") == true ? 1 : 0]);
                                break;
                            case "nv_cueMapSize":
                                var map = textures?.GetValueOrDefault("nv_cueMap");
                                Set(name, [map?.Width ?? 1, map?.Height ?? 1]);
                                break;
                            case "anchor": Set(name, [frame.Anchor.X, frame.Anchor.Y]); break;
                            case "resolution": Set(name, [size.Width, size.Height]); break;
                            case "energy": Set(name, [energy]); break;
                            case "motion": Set(name, [motion]); break;
                            case "bandCount": Set(name, [bands?.Length ?? 0]); break;
                            case "elementCount": Set(name, [elementCount == 0 ? checked(size.Width * size.Height) : elementCount]); break;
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
                if (recording is not null)
                {
                    if (recording.Readback)
                    {
                        recording.Batch.PrepareOutput(recording.Index, CreateTarget(size));
                    }
                    if (ShaderNative.Record(effect, recording.Batch.Handle, driver, size.Width, size.Height, recording.Index,
                        recording.Readback ? 1 : 0) == 0)
                    {
                        throw new InvalidOperationException($"{recording.Backend} HLSL: {ShaderNative.Error(effect)}");
                    }
                    Backend = recording.Backend;
                    return null;
                }
                return Render(CreateTarget(size), transfers);
            }
            catch
            {
                conversion = null;
                throw;
            }
            finally
            {
                if (conversion is null || conversion != lastConversion)
                {
                    inputStaging?.Dispose();
                    inputStaging = null;
                }
                lastConversion = conversion;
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

    private SKImage Render(SKImageInfo output, ShaderTransfers? transfers)
    {
        if (automatic && Backend != ShaderBackend.Cpu)
        {
            try
            {
                var image = RenderOn(ShaderBackend.Gpu, output, transfers);
                Backend = ShaderBackend.Gpu;
                return image;
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or InvalidOperationException)
            {
                ShaderNative.Reset(effect);
                FallbackReason = ex.Message;
                Backend = ShaderBackend.Cpu;
            }
        }
        return RenderOn(Backend, output, transfers);
    }

    private SKImage RenderOn(ShaderBackend backend, SKImageInfo output, ShaderTransfers? transfers)
    {
        if (ShaderNative.Draw(effect, ShaderNative.Driver(backend), output.Width, output.Height, out var image) == 0)
        {
            image.Dispose();
            throw new InvalidOperationException($"{backend} HLSL: {ShaderNative.Error(effect)}");
        }
        return image.Take(output, transfers);
    }

    private ulong InputVersion(string name, SKImage image)
    {
        // SKImage snapshots are immutable. Neither their native handles nor their pixel addresses are stable identifiers.
        if (!inputs.TryGetValue(name, out var current))
        {
            current = (new(image), 1);
        }
        else if (current.Image.TryGetTarget(out var previous) && ReferenceEquals(previous, image))
        {
            return current.Version;
        }
        else
        {
            current.Image.SetTarget(image);
            current.Version++;
        }
        inputs[name] = current;
        return current.Version;
    }

    private void BindTexture(string name, SKImage? image, List<(SKImage? Source, IDisposable Storage)> images,
        nint driver, ref SKImageInfo? conversion)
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
                if (ShaderNative.HasImageVersions)
                {
                    ShaderNative.SetImageVersioned(effect, name, pixels.GetPixels(), image.Width, image.Height,
                        floating ? 1 : 0, InputVersion(name, image));
                }
                else
                {
                    ShaderNative.SetImage(effect, name, pixels.GetPixels(), image.Width, image.Height, floating ? 1 : 0);
                }
                return;
            }
            pixels.Dispose();
        }
        var info = new SKImageInfo(image.Width, image.Height, type, alpha);
        // The pass lock spans binding and recording. The previous batch has finished using this staging buffer.
        if (driver != 0 && ShaderNative.HasInputStaging)
        {
            var staging = ShaderNative.InputStaging(effect, driver, name, info.Width, info.Height, floating ? 1 : 0,
                checked((nuint)info.RowBytes * (nuint)info.Height));
            if (staging != 0)
            {
                if (!image.ReadPixels(info, staging, info.RowBytes, 0, 0))
                {
                    throw new InvalidOperationException(LanguageCatalog.Get("RenderShaderFailed"));
                }
                ShaderNative.SetImage(effect, name, staging, info.Width, info.Height, floating ? 1 : 0);
                LastMappedInputBytes += (long)info.RowBytes * info.Height;
                return;
            }
        }
        // Record copies pixels into Vulkan buffers before returning. Reuse the primary input only after two conversions in a row.
        // Release other slots, one-off large images and over-budget inputs after each call.
        SKBitmap bitmap;
        var reusable = name == "inputLayer" && (long)info.RowBytes * info.Height <= INPUT_CACHE_BYTES;
        if (reusable)
        {
            conversion = info;
        }
        if (reusable && info == lastConversion)
        {
            bitmap = inputStaging ??= new(info);
        }
        else
        {
            bitmap = new(info);
            images.Add((null, bitmap));
        }
        var copied = image.IsTextureBacked && GpuRenderSession.Current is { } session
            ? session.Run(() => image.ReadPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0))
            : image.ReadPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0);
        if (!copied)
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
            scratch?.Dispose();
            inputStaging?.Dispose();
            inputStaging = null;
            lastConversion = null;
            effect.Dispose();
        }
    }
}
