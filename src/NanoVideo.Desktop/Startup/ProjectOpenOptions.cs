using Avalonia.Controls;
using NanoVideo.Application.Projects;

namespace NanoVideo.Desktop.Startup;

internal sealed record ProjectOpenOptions(Window? Owner = null, UnsavedPolicy Unsaved = UnsavedPolicy.Ask,
    bool OpenWithoutMedia = false, CancellationToken Token = default, Action? Check = null, Action? EnterCommit = null,
    Func<ProjectOpenPlan, bool>? ReviewMissing = null)
{
    public bool Interactive => Unsaved == UnsavedPolicy.Ask;
}
