using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Ui.Tests;

internal static class VariantReviewProject
{
    internal static async Task<(ProjectFile File, CompositionUpdate Update)> CreateAsync(string folder,
        bool replace = false, bool script = false, bool insert = false)
    {
        var text = new Clip(Guid.NewGuid(), "主标题", ClipKind.Text, 0, 8)
        {
            Text = new("ECLIPSE") { FontSize = 50, Bold = true, Tracking = 4 },
            Transform = new() { Position = new(0, 7) }
        };
        var label = new Clip(Guid.NewGuid(), "章节编号", ClipKind.Text, 0, 8)
        {
            Text = new("S I G N A L    /    0 3") { FontSize = 14, Tracking = 2, Color = 0xFFFFDCAD },
            Transform = new() { Position = new(0, 68) }
        };
        var hero = new Clip(Guid.NewGuid(), "日轮", ClipKind.Shape, 0, 8)
        {
            Shape = new() { Kind = VectorKind.Ellipse, Fill = 0xFFFFBD79, GradientEnd = 0x005F326D },
            Curves = [new("Position", [new(0, new Vector2(0, -72)), new(8, new Vector2(0, 16))])],
            Box = new(190, 190)
        };
        var scene = new Clip(Guid.NewGuid(), "天空", ClipKind.Shape, 0, 8)
        {
            Shape = new() { Fill = 0xFF3F285D, GradientEnd = 0xFF111631 }
        };
        var tracks = new[] { Track("标题排版", text), Track("章节", label), Track("光晕", hero), Track("背景", scene) };
        var file = ProjectCreationService.Create(folder, new ProjectDocument("夜航 · 片头", 640, 360, new(30))
        {
            Sequence = new() { Tracks = tracks },
            Scripts = script ? [new(Guid.NewGuid(), "Code", "Helper", "public sealed class Helper { }", [])
            {
                Path = "Assets/Helper.cs"
            }] : []
        });
        var basis = file.Document.TimelineId;
        var variant = await CompositionVariants.CreateAsync(file, basis, "夜航 · 现场版");
        var variantId = variant.TimelineId;
        var local = Replace(variant.Sequence, 0, c => c with { Text = c.Text! with { Content = "NIGHT DRIVE" } });
        var source = Replace(file.Document.Sequence, 0, c => c with
        {
            Id = replace ? Guid.NewGuid() : c.Id, Name = replace ? "替换标题" : c.Name,
            Text = c.Text! with { Content = replace || insert ? "ECLIPSE" : "AFTERGLOW", FontSize = 54 }
        });
        source = Replace(source, 2, c => c with { Shape = c.Shape! with { Fill = 0xFF8CFFD7 }, Box = new(220, 220) });
        source = Replace(source, 3, c => c with { Shape = c.Shape! with { Fill = 0xFF196574, GradientEnd = 0xFF0E1B36 } });
        if (insert)
        {
            var added = Track("本地标志", label with
            {
                Id = Guid.NewGuid(), Text = new("LIVE") { FontSize = 18, Bold = true, Tracking = 2 },
                Transform = new() { Position = new(-247, -131) }
            });
            local = local with { Tracks = [local.Tracks[0], added, .. local.Tracks.Skip(1)] };
            source = source with { Tracks = [source.Tracks[0] with { RenderQueue = 1200 }, .. source.Tracks.Skip(1)] };
        }
        var current = variant with
        {
            Sequence = local,
            Timelines = variant.Timelines.Select(item => item.Id == basis ? item with { Sequence = source } : item).ToArray()
        };
        foreach (var name in new[] { "先行预告", "巡演 · 第一场" })
        {
            var instance = new Clip(Guid.NewGuid(), "片头", ClipKind.Composition, 0, 8) { CompositionId = variantId };
            current = TimelineFiles.Create(current, name) with { Sequence = new() { Tracks = [Track("片头", instance)] } };
        }
        file = file with { Document = current };
        return (file, await CompositionVariants.CheckAsync(file, variantId));
    }

    private static Track Track(string name, Clip clip) => new(Guid.NewGuid(), name, TrackKind.Standard) { Clips = [clip] };

    private static TimelineSequence Replace(TimelineSequence sequence, int index, Func<Clip, Clip> change) => sequence with
    {
        Tracks = sequence.Tracks.Select((t, i) => i == index ? t with { Clips = [change(t.Clips[0])] } : t).ToArray()
    };
}
