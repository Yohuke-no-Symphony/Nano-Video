using System.Runtime.CompilerServices;
using System.Text.Json;

namespace NanoVideo.Rendering.Effects;

/// <summary>绘制节点的可选样式。组和轨道样式按谱面序号对应，缺少的项采用通用布局。</summary>
public sealed record NoteStyle
{
    private static readonly ConditionalWeakTable<string, NoteStyle> parsed = new();

    public bool SplitTitlePrefix { get; init; }
    public int? Bands { get; init; }
    public double HoldSeconds { get; init; }
    public float Lift { get; init; }
    public float LiftStart { get; init; }
    public float LiftEnd { get; init; }
    public NoteRowLabel[] IntroLabels { get; init; } = [];
    public NoteTrackStyle[] Tracks { get; init; } = [];
    public NoteGroupStyle[] Groups { get; init; } = [];

    public static NoteStyle? Read(IReadOnlyDictionary<string, string> settings)
    {
        if (!settings.TryGetValue(nameof(NoteStyle), out var json))
        {
            return null;
        }
        // 预览、导出可能并行求值同一个节点。仅复用同一配置字符串对应的解析结果。
        return parsed.GetValue(json, static value =>
        {
            try
            {
                var style = JsonSerializer.Deserialize<NoteStyle>(value);
                if (style is null || style.Tracks is null || style.Groups is null || style.IntroLabels is null ||
                    style.Bands is <= 0 || style.HoldSeconds < 0 || style.LiftEnd < style.LiftStart ||
                    style.Tracks.Any(t => t is null || t.ColorIndex < 0 || t.DurationScale <= 0 || t.Gap < 0 ||
                        t.HalfHeight <= 0 || t.IntroHalfHeight <= 0) ||
                    style.Groups.Any(g => g?.AdditionalColors is null || g.LabelRows < 0) ||
                    style.IntroLabels.Any(l => l is null || l.Group < 0 || l.ColorIndex < 0))
                {
                    throw new InvalidDataException(nameof(NoteStyle));
                }
                return style;
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException(nameof(NoteStyle), ex);
            }
        });
    }
}
