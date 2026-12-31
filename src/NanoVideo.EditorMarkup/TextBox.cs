namespace NanoVideo.EditorMarkup;

public sealed class TextBox : Primitives.TemplatedControl
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<TextBox, string?>(nameof(Text));

    public string? Text { get; set; }
    public string? Watermark { get; set; }
    public string? PlaceholderText { get; set; }
}
