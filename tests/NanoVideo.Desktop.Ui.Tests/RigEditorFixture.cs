using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

internal static class RigEditorFixture
{
    public static ProjectFile Create(string root)
    {
        var assets = Directory.CreateDirectory(Path.Combine(root, "Assets"));
        var image = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, "Assets/Ribbon.png");
        using (var bitmap = new SKBitmap(320, 180))
        using (var canvas = new SKCanvas(bitmap))
        using (var paint = new SKPaint { IsAntialias = true })
        {
            canvas.Clear(SKColors.Transparent);
            paint.Color = new(31, 151, 175);
            canvas.DrawRoundRect(new SKRect(39, 75, 279, 105), 15, 15, paint);
            paint.Color = new(220, 249, 247);
            canvas.DrawRoundRect(new SKRect(46, 82, 272, 86), 2, 2, paint);
            for (var x = 55; x < 270; x += 15)
            {
                canvas.DrawCircle(x, 96, 3, paint);
            }
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(Path.Combine(assets.FullName, image.Name), data.ToArray());
        }
        var pivot = new RigBone(Guid.NewGuid(), "Pivot", new(55, 90), 105);
        var tip = new RigBone(Guid.NewGuid(), "Tip", new(105, 0), 105) { ParentId = pivot.Id };
        var target = new RigIk(Guid.NewGuid(), "Tip IK", tip.Id, new(239, 130));
        var rig = new RigAsset(Guid.NewGuid(), 320, 180)
        {
            Bones = [pivot, tip],
            Constraints = [target]
        };
        var grid = RigMesh.Grid(pivot.Id, default, new(320, 180), 12, 6);
        var mesh = RigMeshTools.Auto(grid, new(rig), new HashSet<Guid>());
        rig = rig with { Slots = [new(Guid.NewGuid(), "Ribbon", image.Id, mesh)] };
        var doc = new ProjectDocument("Rig", rig.Width, rig.Height, new(30))
        {
            Assets = [image],
            Resources = [new(rig.Id, "Assets/Ribbon.nvrig", JsonSerializer.Serialize(rig))]
        };
        return ProjectStore.Persist(TimelineFiles.Prepare(new(Path.Combine(root, "Rig.nvproj"), doc)));
    }
}
