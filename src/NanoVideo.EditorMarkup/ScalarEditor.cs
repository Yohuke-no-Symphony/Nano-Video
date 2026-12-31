namespace NanoVideo;

public sealed class ScalarEditor : InputElement
{
    public static readonly StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<ScalarEditor, double>(nameof(Value));

    public double Value { get; set; }
    public double Step { get; set; }
    public double Minimum { get; set; }
    public double Maximum { get; set; }
    public bool Integer { get; set; }
}
