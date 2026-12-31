namespace NanoVideo.EditorMarkup;

public sealed class NumericUpDown : Primitives.TemplatedControl
{
    public static readonly StyledProperty<decimal?> ValueProperty =
        AvaloniaProperty.Register<NumericUpDown, decimal?>(nameof(Value));

    public decimal? Value { get; set; }
}
