using NanoVideo.Application.Tasks;

namespace NanoVideo.Desktop.Studio;

internal sealed class BakeProgress(StudioTaskContext task) : IProgress<double>
{
    public void Report(double value) => task.ReportProgress(new("Tasks.Bake", value, 1));
}
