namespace NanoVideo.EditorMarkup;

public class ListBox : Primitives.TemplatedControl
{
    public static readonly StyledProperty<System.Collections.IEnumerable?> ItemsSourceProperty =
        AvaloniaProperty.Register<ListBox, System.Collections.IEnumerable?>(nameof(ItemsSource));

    public System.Collections.IEnumerable? ItemsSource { get; set; }
}
