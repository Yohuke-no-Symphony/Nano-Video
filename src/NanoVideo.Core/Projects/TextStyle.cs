namespace NanoVideo.Core.Projects;

public record TextStyle
{
    public string Family { get; init; } = "";
    public Guid? FontAssetId { get; init; }
    public int FaceIndex { get; init; }
    public int Weight { get; init; } = 400;
    public int Width { get; init; } = 5;
    public double FontSize { get; init; } = 72;
    public bool Bold { get; init; }
    public bool Italic { get; init; }
    public bool Underline { get; init; }
    public bool Strike { get; init; }
    public uint Color { get; init; } = 0xFFFFFFFF;
    public double Tracking { get; init; }
    public double LineHeight { get; init; } = 1.25;
    public ParagraphAlign Alignment { get; init; } = ParagraphAlign.Center;
    public int VerticalAlignment { get; init; } = 1;
    public int WrapMode { get; init; } = 1;
    public bool ShrinkToFit { get; init; }
    public double MarginLeft { get; init; }
    public double MarginRight { get; init; }
    public double MarginVertical { get; init; }
    public double ReferenceWidth { get; init; }
    public double ReferenceHeight { get; init; }
    public double Match { get; init; } = .5;
    public double FillBlur { get; init; }
    public uint Outline { get; init; } = 0xFF000000;
    public double OutlineWidth { get; init; }
    public double OutlineBlur { get; init; }
    public Vector2 ShadowOffset { get; init; } = new(2, 2);
    public uint ShadowColor { get; init; }
    public double ShadowBlur { get; init; } = 2;
}
