using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Localization;
using NanoVideo.Rendering;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Pipeline;

internal sealed partial class FramePipeline
{
    private readonly Dictionary<Guid, MaterialAsset> materials = [];
    private readonly Dictionary<Guid, MaterialProgram> materialPasses = [];

    private string? FontPath(Guid id) => AssetCatalog.ResolveFont(file.Document, file.DirectoryPath, id);

    private MaterialAsset Material(Guid id)
    {
        if (!materials.TryGetValue(id, out var asset))
        {
            var item = file.Document.Resources.FirstOrDefault(r => r.Id == id && !r.Missing && r.Extension == ".nvmat")
                ?? throw new InvalidDataException($".nvmat: {id}");
            asset = JsonSerializer.Deserialize<MaterialAsset>(item.Source) ?? throw new InvalidDataException(item.Path);
            materials[id] = asset with { Id = id };
        }
        return materials[id];
    }

    private MaterialProgram CompileMaterial(MaterialAsset asset)
    {
        if (!materialPasses.TryGetValue(asset.Id, out var program))
        {
            if (asset.Passes.Length == 0 && file.Document.Graphs.Any(g => g.Id == asset.ShaderId && g.Kind == GraphKind.Shader))
            {
                var compiled = ShaderGraph(asset.ShaderId);
                program = new(compiled.Bind(asset), id => compiled.Sources[id]);
            }
            else
            {
                program = new(asset, ShaderSource);
            }
            materialPasses[asset.Id] = program;
            if (!program.CanScalePreview || program.UsesHistory)
            {
                requiresOriginal = true;
                CanScalePreview = false;
            }
        }
        return program;
    }

    private string? ValidateMaterialWrites(ComponentInputs source, MaterialParameterWrite[] writes)
    {
        for (var i = 0; i < writes.Length; i++)
        {
            var write = writes[i];
            var slot = source.Materials.FirstOrDefault(item => item.EffectId == write.EffectId);
            if (!slot.Enabled || string.IsNullOrWhiteSpace(write.Name) ||
                !materialPasses.TryGetValue(slot.MaterialId, out var program))
            {
                return LanguageCatalog.Get("ScriptWorkerInvalidResponse");
            }
            var name = write.Name;
            var graphId = slot.Role == EffectRole.ShaderGraph ? slot.MaterialId : materials[slot.MaterialId].ShaderId;
            if (shaderUniforms.TryGetValue(graphId, out var uniforms) && Guid.TryParse(name, out var id))
            {
                name = uniforms.GetValueOrDefault(id.ToString("N"), name);
                writes[i] = write with { Name = name };
            }
            if (write.TextureId is { } texture)
            {
                if (!program.UsesTexture(name))
                {
                    return LanguageCatalog.Format("GraphMaterialPropertyInvalid", name);
                }
                // Only component references are guaranteed to travel with copies and frozen exports.
                if (texture != Guid.Empty && (!source.Objects.Values.Contains(texture) ||
                    !file.Document.Assets.Any(a => a.Id == texture && a.Kind is AssetKind.Image or AssetKind.Video)))
                {
                    return LanguageCatalog.Format("ComponentTextureInvalid", name);
                }
            }
            else if (!write.FitsShader() || !program.AcceptsNumeric(name, write.Value.Count))
            {
                return LanguageCatalog.Format("GraphMaterialPropertyInvalid", name);
            }
        }
        return null;
    }

    private async ValueTask<Action<SKCanvas>> MaterialLayer(MaterialInstance instance, FrameContext frame,
        Action<SKCanvas> input, Action<SKCanvas>? second, CancellationToken token, float progress = 0,
        float energy = 1, float motion = 1, uint tint = 0xFFFFFFFF, float[]? bands = null,
        EffectInstance? effect = null, double seconds = 0, PropertyFrame? properties = null, Guid owner = default,
        Guid nodeId = default, Func<SKSizeI, SKImage?>? cueMap = null)
    {
        var material = Material(instance.MaterialId);
        var program = CompileMaterial(material);
        var request = renderRequest.Value;
        var raster = program.CanScalePreview && request is not null ? request.RasterSize(Size) : Size;
        var values = new Dictionary<string, float[]>(instance.Values);
        if (effect is not null)
        {
            owner = effect.Id;
            var names = shaderUniforms.GetValueOrDefault(effect.GraphId);
            string Parameter(string key) => names?.GetValueOrDefault(key) ?? key;
            foreach (var (key, value) in effect.Parameters)
            {
                var name = Parameter(key);
                if (program.AcceptsNumeric(name, 1))
                {
                    values[name] = [(float)value];
                }
            }
            foreach (var (key, v) in effect.VectorParameters)
            {
                var name = Parameter(key);
                if (program.AcceptsNumeric(name, 2))
                {
                    values[name] = [(float)v.X, (float)v.Y];
                }
            }
            if (effect.ExtendedParameters is { } extended)
            {
                foreach (var (key, value) in extended)
                {
                    var name = Parameter(key);
                    if (program.AcceptsNumeric(name, value.Count))
                    {
                        values[name] = value.ToFloats();
                    }
                }
            }
            foreach (var curve in effect.Curves.Where(c => c.Keys.Length > 0))
            {
                var name = Parameter(curve.Property);
                if (!program.AcceptsNumeric(name, curve.Channels))
                {
                    continue;
                }
                values[name] = curve.EvaluateValue(seconds).ToFloats();
            }
            if (properties is not null)
            {
                foreach (var key in effect.Drivers.Keys.Union(effect.Bakes.Keys))
                {
                    var name = Parameter(key);
                    if (program.IsNumeric(name))
                    {
                        values[name] = properties.Read(effect.Id, key).ToFloats();
                    }
                }
                // Keep writes in evaluation order and capture them before a deferred draw or history step.
                if (properties.MaterialWrites is { } writes)
                {
                    Dictionary<string, Guid>? textures = null;
                    foreach (var write in writes[effect.Id])
                    {
                        if (write.TextureId is { } texture)
                        {
                            (textures ??= new(instance.Textures))[write.Name] = texture;
                        }
                        else
                        {
                            values[write.Name] = write.Value.ToFloats();
                        }
                    }
                    if (textures is not null)
                    {
                        instance = instance with { Textures = textures };
                    }
                }
            }
        }
        Dictionary<string, Action<SKCanvas>> decoded = [];
        Dictionary<string, SKImage> pictures = [];
        foreach (var (name, id) in program.TextureBindings(instance))
        {
            if (!images.ContainsKey(id) && !videos.ContainsKey(id) &&
                file.Document.Assets.FirstOrDefault(a => a.Id == id) is { } dynamicSource)
            {
                var path = AssetCatalog.ResolvePlayback(file, dynamicSource);
                if (dynamicSource.Kind == AssetKind.Image)
                {
                    await LoadImageAsync(dynamicSource, path, token).ConfigureAwait(false);
                }
                else if (dynamicSource.Kind == AssetKind.Video)
                {
                    var dynamicVideo = await NanoVideo.Media.VideoSource.OpenAsync(path, token).ConfigureAwait(false);
                    videos.Add(id, dynamicVideo);
                    proxies.Attach(dynamicVideo, file.CacheProjectDirectory, path, dynamicSource.ImportSettings);
                }
            }
            if (images.TryGetValue(id, out var image))
            {
                pictures[name] = image;
            }
            else if (videos.TryGetValue(id, out var video))
            {
                var picture = await ReadFrameAsync(id, video, frame.SourceSeconds, token, program.CanScalePreview)
                    .ConfigureAwait(false);
                decoded[name] = canvas =>
                {
                    using var pixels = VideoPixels.Borrow(picture);
                    DrawImage(canvas, pixels, new(video.Width, video.Height));
                };
            }
            else
            {
                throw new InvalidDataException($"Texture2D {name}: {id}");
            }
        }
        if ((previewRecording.Value ?? exportRecording.Value)?.Work is { Available: true } work && program.UsesInput && !program.UsesInputB && !program.UsesTextMap &&
            !program.UsesHistory && input.Target is ImageLayer or VideoLayer && decoded.Count == 0 && pictures.Count == 0)
        {
            // Independent inputs read no other layers. Keep timing local to each task to preserve the start time of other passes on the main thread.
            var timing = request is null ? null : new PreviewRender(request.Divisor);
            var ready = work.Record(target => Apply(target, null, timing));
            var counted = false;
            return canvas =>
            {
                ready(canvas);
                if (!counted && timing is not null)
                {
                    request!.IncludeMaterial(timing);
                    counted = true;
                }
            };
        }
        return ScheduleShader(new(owner, nodeId, instance.MaterialId), frame.FrameIndex, program.UsesHistory,
            (canvas, history) => Apply(canvas, history, request));

        void Apply(SKCanvas? canvas, ShaderHistory? history, PreviewRender? profile) =>
            surfaces.WithInput(program.UsesInput ? input : null,
                layer => surfaces.WithInput(program.UsesInputB ? second : null, other =>
        {
            var bindings = new Dictionary<string, SKImage>(pictures);
            using var map = program.UsesTextMap ? cueMap?.Invoke(raster) : null;
            if (map is not null)
            {
                bindings.Add("nv_cueMap", map);
            }
            void Draw(int index)
            {
                if (index == decoded.Count)
                {
                    profile?.BeginShader();
                    if (canvas is null)
                    {
                        program.Advance(raster, frame, layer, other, values, bindings, history!, progress, energy, motion,
                            tint, bands, instance, owner, profile?.Transfers);
                    }
                    else
                    {
                        program.Draw(canvas, raster, frame, layer, other, values, bindings, progress, energy, motion, tint,
                            bands, Size, instance, owner, history, profile?.Transfers);
                    }
                    profile?.EndShader(program.Backend);
                    return;
                }
                var (name, render) = decoded.ElementAt(index);
                surfaces.WithInput(render, image =>
                {
                    bindings[name] = image!;
                    Draw(index + 1);
                }, raster, profile);
            }
            Draw(0);
        }, raster, profile), raster, profile);
    }

    private async ValueTask<Action<SKCanvas>> DrawCommands(DrawCommand[] commands, FrameContext frame, CancellationToken token,
        Guid owner, Guid nodeId, Func<SKSizeI, SKImage?> cueMap)
    {
        if (commands.All(c => c.Material is null && c.TextStyleId is null))
        {
            return canvas => GeometryPass.Draw(canvas, commands, images, fonts);
        }
        List<Action<SKCanvas>> draws = [];
        foreach (var command in commands)
        {
            Action<SKCanvas> draw = canvas => GeometryPass.Draw(canvas, [command], images, fonts);
            if (command.Shape == ShapeKind.Text && command.TextStyleId is { } id)
            {
                var text = fonts.Resolve(new(command.Content) { StyleId = id }, file.Document.Resources);
                draw = canvas =>
                {
                    using var restore = new SKAutoCanvasRestore(canvas);
                    canvas.RotateDegrees(command.Rotation, command.X + command.Width / 2, command.Y + command.Height / 2);
                    TextPass.Draw(canvas, SKRect.Create(command.X, command.Y, command.Width, command.Height), text,
                        frameSize: new(Size.Width, Size.Height), fonts: fonts);
                };
            }
            draws.Add(command.Material is { } instance
                ? await MaterialLayer(instance, frame, draw, null, token, owner: owner, nodeId: nodeId, cueMap: cueMap)
                    .ConfigureAwait(false) : draw);
        }
        return Compose(draws);
    }
}
