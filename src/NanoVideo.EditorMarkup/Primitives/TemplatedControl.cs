namespace NanoVideo.EditorMarkup.Primitives;

public abstract class TemplatedControl : InputElement
{
    public static readonly StyledProperty<IBrush?> BackgroundProperty =
        AvaloniaProperty.Register<TemplatedControl, IBrush?>(nameof(Background));
    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        AvaloniaProperty.Register<TemplatedControl, IBrush?>(nameof(Foreground));

    public Thickness Padding { get; set; }
    public IBrush? Background { get; set; }
    public IBrush? Foreground { get; set; }
    public double FontSize { get; set; }
}
