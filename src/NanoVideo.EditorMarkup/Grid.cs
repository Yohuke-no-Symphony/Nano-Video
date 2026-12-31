namespace NanoVideo.EditorMarkup;

public sealed class Grid : Primitives.Panel
{
    public string? ColumnDefinitions { get; set; }
    public string? RowDefinitions { get; set; }
    public double RowSpacing { get; set; }
    public double ColumnSpacing { get; set; }

    public static readonly AttachedProperty<int> ColumnProperty =
        AvaloniaProperty.RegisterAttached<Grid, InputElement, int>("Column");

    public static int GetColumn(InputElement control) => control.GetValue(ColumnProperty);
    public static void SetColumn(InputElement control, int value) => control.SetValue(ColumnProperty, value);

    public static readonly AttachedProperty<int> RowProperty =
        AvaloniaProperty.RegisterAttached<Grid, InputElement, int>("Row");

    public static int GetRow(InputElement control) => control.GetValue(RowProperty);
    public static void SetRow(InputElement control, int value) => control.SetValue(RowProperty, value);

    public static readonly AttachedProperty<int> ColumnSpanProperty =
        AvaloniaProperty.RegisterAttached<Grid, InputElement, int>("ColumnSpan");

    public static int GetColumnSpan(InputElement control) => control.GetValue(ColumnSpanProperty);
    public static void SetColumnSpan(InputElement control, int value) => control.SetValue(ColumnSpanProperty, value);

    public static readonly AttachedProperty<int> RowSpanProperty =
        AvaloniaProperty.RegisterAttached<Grid, InputElement, int>("RowSpan");

    public static int GetRowSpan(InputElement control) => control.GetValue(RowSpanProperty);
    public static void SetRowSpan(InputElement control, int value) => control.SetValue(RowSpanProperty, value);
}
