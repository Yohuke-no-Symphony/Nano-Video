using NanoVideo.Core.Projects;
using SkiaSharp;

namespace NanoVideo.Rendering;

public static class TexturedTriangles
{
    public static void Draw(SKCanvas canvas, SKImage texture, Vector2[] positions, Vector2[] uv,
        int[] indices, double opacity = 1, double[]? vertexOpacity = null)
    {
        if (indices.Length == 0 || opacity <= 0)
        {
            return;
        }
        // Reuse projected vertices for indexed meshes. Skia accepts only ushort indices, so expand larger meshes.
        var indexed = positions.Length <= ushort.MaxValue + 1 && positions.Length < indices.Length;
        var points = new SKPoint[indexed ? positions.Length : indices.Length];
        var coordinates = new SKPoint[points.Length];
        var colors = vertexOpacity is null ? null : new SKColor[points.Length];
        for (var i = 0; i < points.Length; i++)
        {
            var index = indexed ? i : indices[i];
            var p = positions[index];
            points[i] = new((float)p.X, (float)p.Y);
            var sample = uv[index];
            coordinates[i] = new((float)(sample.X * texture.Width), (float)(sample.Y * texture.Height));
            if (colors is not null)
            {
                colors[i] = SKColors.White.WithAlpha((byte)Math.Round(Math.Clamp(vertexOpacity![index], 0, 1) * 255));
            }
        }
        using var shader = texture.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp,
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        using var paint = new SKPaint
        {
            Shader = shader, Color = SKColors.White.WithAlpha((byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255))
        };
        ushort[]? elements = null;
        if (indexed)
        {
            elements = new ushort[indices.Length];
            for (var i = 0; i < elements.Length; i++)
            {
                elements[i] = checked((ushort)indices[i]);
            }
        }
        canvas.DrawVertices(SKVertexMode.Triangles, points, coordinates, colors, SKBlendMode.Modulate, elements, paint);
    }
}
