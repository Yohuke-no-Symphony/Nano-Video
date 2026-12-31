namespace NanoVideo.EditorMarkup;

public sealed class TreeView : Primitives.TemplatedControl
{
    public static readonly StyledProperty<System.Collections.IEnumerable?> ItemsSourceProperty =
        AvaloniaProperty.Register<TreeView, System.Collections.IEnumerable?>(nameof(ItemsSource));

    public System.Collections.IEnumerable? ItemsSource { get; set; }
}
