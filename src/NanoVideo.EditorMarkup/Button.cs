namespace NanoVideo.EditorMarkup;

public sealed class Button : Primitives.ContentControl
{
    public static readonly StyledProperty<System.Windows.Input.ICommand?> CommandProperty =
        AvaloniaProperty.Register<Button, System.Windows.Input.ICommand?>(nameof(Command));

    public System.Windows.Input.ICommand? Command { get; set; }
    public string? Icon { get; set; }
}
