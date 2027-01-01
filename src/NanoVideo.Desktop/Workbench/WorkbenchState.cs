namespace NanoVideo.Desktop.Workbench;

internal sealed record WorkbenchState
{
    public double PreviewVolume { get; init; } = 1;
    public bool ProjectTwoColumns { get; init; }
    public double ProjectThumbnailSize { get; init; }
    public double? AssetTreeWidth { get; init; }
    public double? TimelineHeaderWidth { get; init; }
    public WindowPlacement? MainWindow { get; init; }
    public WindowPlacement? WelcomeWindow { get; init; }
}
