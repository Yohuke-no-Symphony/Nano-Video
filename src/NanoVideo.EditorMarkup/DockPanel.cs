namespace NanoVideo.EditorMarkup;

public sealed class DockPanel : Primitives.Panel
{
    public static readonly AttachedProperty<string> DockProperty =
        AvaloniaProperty.RegisterAttached<DockPanel, InputElement, string>("Dock", "Left");

    public static string GetDock(InputElement control) => control.GetValue(DockProperty);
    public static void SetDock(InputElement control, string value) => control.SetValue(DockProperty, value);
}
