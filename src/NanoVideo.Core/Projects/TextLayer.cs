namespace NanoVideo.Core.Projects;

/// <summary>可编辑文字的内容、排版与逐字显示范围。</summary>
public sealed record TextLayer(string Content)
{
    public string Family { get; init; } = "";
    public double FontSize { get; init; } = 72;
    public bool Bold { get; init; }
    public uint Color { get; init; } = 0xFFFFFFFF;
    public double Tracking { get; init; }
    public double LineHeight { get; init; } = 1.25;
    public ParagraphAlign Alignment { get; init; } = ParagraphAlign.Center;
    public double Reveal { get; init; } = 1;
    public double Rise { get; init; }
}
