namespace NanoVideo.EditorMarkup.Primitives;

public abstract class Panel : InputElement
{
    public static readonly StyledProperty<IBrush?> BackgroundProperty =
        AvaloniaProperty.Register<Panel, IBrush?>(nameof(Background));

    [Avalonia.Metadata.Content]
    public IList<InputElement> Children { get; } = [];
    public IBrush? Background { get; set; }
}
