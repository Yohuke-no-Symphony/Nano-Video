using NanoVideo.Core.Projects;
using SkiaSharp;

namespace NanoVideo.Rendering;

public sealed class RigRenderer
{
    public void Draw(SKCanvas canvas, SKRect bounds, RigBinding binding, RigFrame frame,
        IReadOnlyDictionary<Guid, SKImage> images, Guid? isolatedSlot = null)
    {
        using var state = new SKAutoCanvasRestore(canvas);
        var asset = binding.Asset;
        canvas.Translate(bounds.Left, bounds.Top);
        canvas.Scale(bounds.Width / asset.Width, bounds.Height / asset.Height);
        foreach (var slot in asset.Slots)
        {
            var opacity = frame.Opacity(slot);
            if (opacity <= 0 || isolatedSlot.HasValue && isolatedSlot != slot.Id)
            {
                continue;
            }
            var id = frame.Image(slot);
            if (!images.TryGetValue(id, out var texture))
            {
                throw RigBinding.Invalid($"{slot.Name} · {id}");
            }
            var mesh = slot.Mesh;
            var positions = new Vector2[mesh.Vertices.Length];
            var uv = new Vector2[positions.Length];
            double[]? coverage = null;
            for (var i = 0; i < positions.Length; i++)
            {
                var vertex = mesh.Vertices[i];
                positions[i] = binding.Skin(vertex, frame);
                uv[i] = vertex.UV;
                if (vertex.Opacity != 1)
                {
                    if (coverage is null)
                    {
                        coverage = new double[positions.Length];
                        Array.Fill(coverage, 1);
                    }
                    coverage[i] = vertex.Opacity;
                }
            }
            TexturedTriangles.Draw(canvas, texture, positions, uv, mesh.Indices, opacity, coverage);
        }
    }
}
