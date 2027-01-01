using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using NanoVideo.Core.Graph;
using NanoVideo.Graph;
using SkiaSharp;

namespace NightVoyage;

internal sealed partial class Illustration(SKCanvas canvas, int width, int height, int seed) : IDisposable
{
    private readonly Random random = new(seed);
    private readonly SKPaint ink = new() { IsAntialias = true };
    private readonly int w = width;
    private readonly int h = height;
    private readonly bool portrait = height > width;

    private static void Main(string[] args)
    {
        var folder = Path.GetFullPath(args.Single());
        Directory.CreateDirectory(folder);
        Draw("月海", 1920, 1080, 47, art => art.Harbour(false));
        Draw("月海竖幅", 1080, 1920, 43, art => art.Harbour(false));
        Draw("暮雨", 1920, 1080, 871, art => art.Harbour(true));
        Draw("星屑", 1920, 1080, 21, art => art.Sparks());
        Draw("远帆", 450, 360, 312, art => art.Boat());
        WriteGraph(Path.Combine(folder, "星轨.nvgraph"));

        void Draw(string name, int width, int height, int seed, Action<Illustration> draw)
        {
            using var bitmap = new SKBitmap(width, height);
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(SKColors.Transparent);
            using var art = new Illustration(canvas, width, height, seed);
            draw(art);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            using var stream = File.Create(Path.Combine(folder, name + ".png"));
            data.SaveTo(stream);
        }
    }

    private static void WriteGraph(string path)
    {
        var layer = Subgraphs.Port(true, "星屑", "Layer", 20, 20) with
        {
            Id = Id(1), Settings = new() { ["Role"] = "A" }
        };
        var strength = Subgraphs.Port(true, "星光强度", "Number", 20, 182, .86) with { Id = Id(2) };
        var transform = NodeCatalog.Create("Transform", 370, 20) with { Id = Id(3) };
        var output = Subgraphs.Port(false, "画面", "Layer", 702, 20) with { Id = Id(4) };
        var graph = new GraphAsset(Id(5), "星轨", new([layer, strength, transform, output],
        [
            new(layer.Id, "value", transform.Id, "input"),
            new(strength.Id, "value", transform.Id, "opacity"),
            new(transform.Id, "layer", output.Id, "value")
        ])) { Kind = GraphKind.Filter, Path = "Assets/潮汐来信/星轨.nvgraph" };
        File.WriteAllText(path, JsonSerializer.Serialize(graph, new JsonSerializerOptions
        {
            WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            Converters = { new JsonStringEnumConverter() }
        }));

        static Guid Id(int value) => Guid.Parse($"1f37f9f4-bf27-43f9-8bc1-{value:D12}");
    }

    private float R(float min, float max) => random.NextSingle() * (max - min) + min;

    private SKPaint Paint(uint color, float stroke = 0)
    {
        ink.Color = new(color);
        ink.Style = stroke > 0 ? SKPaintStyle.Stroke : SKPaintStyle.Fill;
        ink.StrokeWidth = stroke;
        return ink;
    }

    private void Fade(SKRect rect, params uint[] colors)
    {
        using var shader = SKShader.CreateLinearGradient(new(0, rect.Top), new(0, rect.Bottom),
            colors.Select(color => new SKColor(color)).ToArray(), null, SKShaderTileMode.Clamp);
        using var brush = new SKPaint { Shader = shader };
        canvas.DrawRect(rect, brush);
    }

    private void Aura(float x, float y, float rx, float ry, uint color)
    {
        var start = new SKColor(color);
        using var shader = SKShader.CreateRadialGradient(SKPoint.Empty, 1, [start, start.WithAlpha(0)], null,
            SKShaderTileMode.Clamp);
        using var brush = new SKPaint { Shader = shader };
        canvas.Save();
        canvas.Translate(x, y);
        canvas.Scale(rx, ry);
        canvas.DrawRect(-1, -1, 2, 2, brush);
        canvas.Restore();
    }

    private void Line(float x, float y, float endX, float endY, float stroke, uint color) =>
        canvas.DrawLine(x, y, endX, endY, Paint(color, stroke));

    private void Dot(float x, float y, float radius, uint color) => canvas.DrawCircle(x, y, radius, Paint(color));
    private void Box(float x, float y, float width, float height, uint color) =>
        canvas.DrawRect(x, y, width, height, Paint(color));

    private void Fill(uint color, params SKPoint[] points)
    {
        using var path = new SKPath();
        path.AddPoly(points, true);
        canvas.DrawPath(path, Paint(color));
    }

    private void Star(float x, float y, float size, uint color)
    {
        Aura(x, y, size * 2, size * 2, (color & 0xFFFFFF) | 0x44000000);
        Fill(color, new(x, y - size), new(x + size * .13f, y - size * .12f), new(x + size * .72f, y),
            new(x + size * .13f, y + size * .12f), new(x, y + size), new(x - size * .13f, y + size * .12f),
            new(x - size * .72f, y), new(x - size * .13f, y - size * .12f));
    }

    public void Dispose() => ink.Dispose();
}
