namespace NanoVideo.EditorMarkup;

public sealed class CheckBox : Primitives.ContentControl
{
    public static readonly StyledProperty<bool?> IsCheckedProperty =
        AvaloniaProperty.Register<CheckBox, bool?>(nameof(IsChecked));

    public bool? IsChecked { get; set; }
}
