using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;

namespace NanoVideo.Desktop.Startup;

internal sealed record ProjectOpenResult(ProjectOpenStatus Status, StudioController? Studio = null,
    string? Error = null, ProjectAsset[]? Missing = null, string? Path = null, string? Detail = null,
    Exception? Failure = null)
{
    public bool Success => Status is ProjectOpenStatus.Opened or ProjectOpenStatus.Activated;
}
