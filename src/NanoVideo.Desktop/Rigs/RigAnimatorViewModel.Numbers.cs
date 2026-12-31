namespace NanoVideo.Desktop.Rigs;

internal sealed partial class RigAnimatorViewModel
{
    // NumericUpDown publishes its decimal representation when attached or reparented. Accept only
    // changes in that representation so presenting a double never edits the original project value.
    private void SetNumber(double current, decimal number, Action<double> apply)
    {
        if (!refreshing && number != decimal.CreateSaturating(current))
        {
            apply((double)number);
        }
    }

    public decimal DurationInput
    {
        get => decimal.CreateSaturating(Duration);
        set => SetNumber(Duration, value, number => Duration = number);
    }

    public decimal PreviewTimeInput
    {
        get => decimal.CreateSaturating(PreviewTime);
        set => SetNumber(PreviewTime, value, number => PreviewTime = number);
    }

    public decimal WeightInput
    {
        get => decimal.CreateSaturating(Weight);
        set => SetNumber(Weight, value, number => Weight = number);
    }

    public decimal SpeedInput
    {
        get => decimal.CreateSaturating(Speed);
        set => SetNumber(Speed, value, number => Speed = number);
    }

    public decimal OffsetInput
    {
        get => decimal.CreateSaturating(Offset);
        set => SetNumber(Offset, value, number => Offset = number);
    }

    public decimal AtInput
    {
        get => decimal.CreateSaturating(At);
        set => SetNumber(At, value, number => At = number);
    }

    public decimal FadeInput
    {
        get => decimal.CreateSaturating(Fade);
        set => SetNumber(Fade, value, number => Fade = number);
    }

    public decimal KeyXInput
    {
        get => decimal.CreateSaturating(KeyX);
        set => SetNumber(KeyX, value, number => KeyX = number);
    }
}
