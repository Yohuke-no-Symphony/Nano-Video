namespace NanoVideo.EditorMarkup.Primitives;

public abstract class ContentControl : TemplatedControl
{
    [Avalonia.Metadata.Content]
    public object? Content { get; set; }
}
