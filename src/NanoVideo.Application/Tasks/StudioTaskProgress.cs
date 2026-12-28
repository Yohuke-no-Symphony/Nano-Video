namespace NanoVideo.Application.Tasks;

public sealed record StudioTaskProgress(string? Stage = null, double? Completed = null, double? Total = null,
    string? Detail = null)
{
    public double? Fraction => Completed is { } completed && double.IsFinite(completed) &&
        Total is { } total && double.IsFinite(total) && total > 0
        ? Math.Clamp(completed / total, 0, 1)
        : null;
}
