using System.Text.Json;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

internal static class VectorMigration
{
    // 侧文件也可以单独导入，不能只根据清单版本判断是否需要合并。
    internal static T Upgrade<T>(T value, JsonElement json) => value switch
    {
        TimelineDocument timeline => (T)(object)Timeline(timeline, json),
        ProjectDocument project => (T)(object)Project(project, json),
        GraphAsset asset => (T)(object)Graph(asset),
        NodeGraph graph => (T)(object)VectorPorts.Upgrade(graph),
        _ => value
    };

    private static GraphAsset Graph(GraphAsset asset) => asset with { Graph = VectorPorts.Upgrade(asset.Graph) };

    private static ProjectDocument Project(ProjectDocument project, JsonElement json)
    {
        if (project.Timelines.Length > 0)
        {
            var i = 0;
            foreach (var timeline in json.GetProperty("Timelines").EnumerateArray())
            {
                Timeline(project.Timelines[i++], timeline);
            }
        }
        return project with { Graphs = project.Graphs.Select(Graph).ToArray() };
    }

    private static TimelineDocument Timeline(TimelineDocument timeline, JsonElement json)
    {
        var tracks = timeline.Sequence.Tracks;
        if (tracks.Length == 0)
        {
            return timeline;
        }
        var index = 0;
        foreach (var row in json.GetProperty("Sequence").GetProperty("Tracks").EnumerateArray())
        {
            var track = tracks[index];
            var transform = Transform(track.Transform, row);
            tracks[index++] = track with { Transform = transform, Curves = Curves(track.Curves, transform) };
            if (track.Clips.Length == 0)
            {
                continue;
            }
            var clipIndex = 0;
            foreach (var item in row.GetProperty("Clips").EnumerateArray())
            {
                var clip = track.Clips[clipIndex];
                var local = Transform(clip.Transform, item);
                var mask = clip.Mask;
                if (mask is not null)
                {
                    mask = mask with { Offset = Pair(item.GetProperty("Mask"), "Offset", "OffsetX", "OffsetY", mask.Offset) };
                }
                track.Clips[clipIndex++] = clip with
                {
                    Transform = local, Mask = mask, Focus = Pair(item, "Focus", "FocusX", "FocusY", clip.Focus),
                    Curves = Curves(clip.Curves, local, mask)
                };
            }
        }
        return timeline;
    }

    private static ClipTransform Transform(ClipTransform value, JsonElement owner)
    {
        if (!owner.TryGetProperty("Transform", out var json))
        {
            return value;
        }
        return value with
        {
            Position = Pair(json, "Position", "X", "Y", value.Position),
            Scale = Pair(json, "Scale", "ScaleX", "ScaleY", value.Scale),
            Anchor = Pair(json, "Anchor", "AnchorX", "AnchorY", value.Anchor)
        };
    }

    private static Vector2 Pair(JsonElement json, string name, string x, string y, Vector2 fallback)
    {
        var hasX = json.TryGetProperty(x, out var first);
        var hasY = json.TryGetProperty(y, out var second);
        if (!hasX && !hasY)
        {
            return fallback;
        }
        if (json.TryGetProperty(name, out _))
        {
            throw new InvalidDataException(LanguageCatalog.Get("ProjectUnsupportedFormat"));
        }
        var value = new Vector2(hasX ? first.GetDouble() : fallback.X, hasY ? second.GetDouble() : fallback.Y);
        return value.IsFinite ? value : throw new InvalidDataException(LanguageCatalog.Get("SequenceInvalidNumber"));
    }

    private static AnimationCurve[] Curves(AnimationCurve[] curves, ClipTransform transform, LayerMask? mask = null)
    {
        if (curves.Length == 0)
        {
            return curves;
        }
        void Merge(string name, string x, string y, Vector2 fallback)
        {
            var first = Array.Find(curves, c => c.Property == x);
            var second = Array.Find(curves, c => c.Property == y);
            if (first is null && second is null)
            {
                return;
            }
            if (curves.Count(c => c.Property == x || c.Property == y || c.Property == name) !=
                (first is null ? 0 : 1) + (second is null ? 0 : 1))
            {
                throw new InvalidDataException(LanguageCatalog.Get("SequenceInvalidKeyframe"));
            }
            var merged = AnimationCurve.Merge(name, first, second, fallback);
            curves = curves.Where(c => c != first && c != second).ToArray();
            if (merged.Keys.Length != 0)
            {
                curves = [.. curves, merged];
            }
        }

        Merge("Position", "X", "Y", transform.Position);
        Merge("Scale", "ScaleX", "ScaleY", transform.Scale);
        Merge("Anchor", "AnchorX", "AnchorY", transform.Anchor);
        Merge("MaskOffset", "MaskOffsetX", "MaskOffsetY", mask?.Offset ?? default);
        return curves;
    }
}
