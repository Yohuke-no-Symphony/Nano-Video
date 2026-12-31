namespace NanoVideo.Desktop.Tasks;

internal interface ITaskProgress
{
    string Stage { get; }
    string Percentage { get; }
    bool IsIndeterminate { get; }
    double Value { get; }
}
