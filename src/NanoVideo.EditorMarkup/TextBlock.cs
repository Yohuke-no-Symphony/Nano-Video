namespace NanoVideo.EditorMarkup;

public sealed class TextBlock : InputElement
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<TextBlock, string?>(nameof(Text));
    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        AvaloniaProperty.Register<TextBlock, IBrush?>(nameof(Foreground));

    public string? Text { get; set; }
    public TextWrapping TextWrapping { get; set; }
    public double FontSize { get; set; }
    public IBrush? Foreground { get; set; }
}
