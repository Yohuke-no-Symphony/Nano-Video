namespace NanoVideo.EditorMarkup;

public sealed class Border : InputElement
{
    public static readonly StyledProperty<IBrush?> BackgroundProperty =
        AvaloniaProperty.Register<Border, IBrush?>(nameof(Background));
    public static readonly StyledProperty<IBrush?> BorderBrushProperty =
        AvaloniaProperty.Register<Border, IBrush?>(nameof(BorderBrush));

    [Avalonia.Metadata.Content]
    public InputElement? Child { get; set; }
    public CornerRadius CornerRadius { get; set; }
    public Thickness BorderThickness { get; set; }
    public Thickness Padding { get; set; }
    public IBrush? Background { get; set; }
    public IBrush? BorderBrush { get; set; }
}
