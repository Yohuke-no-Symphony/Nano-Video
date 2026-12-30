namespace NanoVideo.Desktop.Rendering;

internal static class PreviewFrameRates
{
    public static IReadOnlyList<int> Choices { get; } = [0, 15, 24, 25, 30, 50, 60];

    public static int Normalize(int value) => Choices.Contains(value) ? value : 0;
}
