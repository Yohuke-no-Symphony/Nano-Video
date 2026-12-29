using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Rendering;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Pipeline;

internal sealed partial class FramePipeline
{
    private readonly Dictionary<Guid, MaterialAsset> materials = [];
    private readonly Dictionary<Guid, MaterialProgram> materialPasses = [];

    private string? FontPath(Guid id) =>
        file.Document.Resources.FirstOrDefault(r => r.Id == id && !r.Missing && r.Extension is ".otf" or ".ttf" or ".ttc") is { } font
            ? font.FrozenPath ?? AssetDisk.Resolve(file.DirectoryPath, font.Path) : null;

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
            materialPasses[asset.Id] = program = new(asset, id =>
            {
                var shader = file.Document.Scripts.FirstOrDefault(s => s.Id == id && s.Kind == "Shader" && !s.Missing)
                    ?? throw new InvalidDataException($".hlsl: {id}");
                return ShaderIncludes.Expand(file.Document.Resources, shader.Path ?? "", shader.Source);
            });
        }
        return program;
    }

    private async ValueTask<Action<SKCanvas>> MaterialLayer(MaterialInstance instance, FrameContext frame,
        Action<SKCanvas> input, Action<SKCanvas>? second, CancellationToken token, float progress = 0,
        float energy = 1, float motion = 1, uint tint = 0xFFFFFFFF, float[]? bands = null,
        EffectInstance? effect = null, double seconds = 0, PropertyFrame? properties = null)
    {
        var material = Material(instance.MaterialId);
        var program = CompileMaterial(material);
        var request = renderRequest.Value;
        var raster = program.CanScalePreview && request is not null ? request.RasterSize(Size) : Size;
        var values = new Dictionary<string, float[]>(instance.Values);
        if (effect is not null)
        {
            foreach (var (name, value) in effect.Parameters)
            {
                if (program.AcceptsNumeric(name, 1))
                {
                    values[name] = [(float)value];
                }
            }
            foreach (var (name, v) in effect.VectorParameters)
            {
                if (program.AcceptsNumeric(name, 2))
                {
                    values[name] = [(float)v.X, (float)v.Y];
                }
            }
            foreach (var curve in effect.Curves.Where(c => c.Keys.Length > 0))
            {
                if (!program.AcceptsNumeric(curve.Property, curve.IsVector ? 2 : 1))
                {
                    continue;
                }
                if (curve.IsVector)
                {
                    var v = curve.EvaluateVector(seconds);
                    values[curve.Property] = [(float)v.X, (float)v.Y];
                }
                else
                {
                    values[curve.Property] = [(float)curve.Evaluate(seconds)];
                }
            }
            if (properties is not null)
            {
                foreach (var key in effect.Drivers.Keys.Union(effect.Bakes.Keys))
                {
                    if (program.IsNumeric(key))
                    {
                        values[key] = properties.Read(effect.Id, key).ToFloats();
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
                var path = AssetCatalog.Resolve(file, dynamicSource);
                if (dynamicSource.Kind == AssetKind.Image)
                {
                    using var bitmap = SKBitmap.Decode(path) ?? throw new InvalidDataException(dynamicSource.Name);
                    bitmap.SetImmutable();
                    images.Add(id, SKImage.FromBitmap(bitmap));
                }
                else if (dynamicSource.Kind == AssetKind.Video)
                {
                    videos.Add(id, await NanoVideo.Media.VideoSource.OpenAsync(path, token).ConfigureAwait(false));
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
                    using var pixels = SKImage.FromPixelCopy(new SKImageInfo(picture.Width, picture.Height,
                        SKColorType.Bgra8888, SKAlphaType.Unpremul), picture.Bgra);
                    DrawImage(canvas, pixels, new(video.Width, video.Height));
                };
            }
            else
            {
                throw new InvalidDataException($"Texture2D {name}: {id}");
            }
        }
        return canvas => surfaces.WithInput(input, layer => surfaces.WithInput(second, other =>
        {
            var bindings = new Dictionary<string, SKImage>(pictures);
            void Draw(int index)
            {
                if (index == decoded.Count)
                {
                    request?.BeginShader();
                    program.Draw(canvas, raster, frame, layer, other, values, bindings, progress, energy, motion, tint,
                        bands, Size, instance, effect?.Id ?? Guid.Empty);
                    request?.EndShader(program.Backend);
                    return;
                }
                var (name, render) = decoded.ElementAt(index);
                surfaces.WithInput(render, image =>
                {
                    bindings[name] = image!;
                    Draw(index + 1);
                }, raster);
            }
            Draw(0);
        }, raster), raster);
    }

    private async ValueTask<Action<SKCanvas>> DrawCommands(DrawCommand[] commands, FrameContext frame, CancellationToken token)
    {
        if (commands.All(c => c.Material is null && c.TextStyleId is null))
        {
            return canvas => GeometryPass.Draw(canvas, commands, images);
        }
        List<Action<SKCanvas>> draws = [];
        foreach (var command in commands)
        {
            Action<SKCanvas> draw = canvas => GeometryPass.Draw(canvas, [command], images);
            if (command.Shape == ShapeKind.Text && command.TextStyleId is { } id)
            {
                var text = TextStyles.Resolve(new(command.Content) { StyleId = id }, file.Document.Resources);
                draw = canvas =>
                {
                    using var restore = new SKAutoCanvasRestore(canvas);
                    canvas.RotateDegrees(command.Rotation, command.X + command.Width / 2, command.Y + command.Height / 2);
                    TextPass.Draw(canvas, SKRect.Create(command.X, command.Y, command.Width, command.Height), text, FontPath, new SKSize(Size.Width, Size.Height));
                };
            }
            draws.Add(command.Material is { } instance
                ? await MaterialLayer(instance, frame, draw, null, token).ConfigureAwait(false) : draw);
        }
        return Compose(draws);
    }
}
