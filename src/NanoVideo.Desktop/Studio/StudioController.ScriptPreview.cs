using NanoVideo.Application.Projects;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.ScriptProjects;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private (ScriptVersion Version, Guid Timeline, string Error)? previewFailure;
    private (FramePipeline Pipeline, FrameContext Frame, SKPicture Picture, PreviewRender Profile)? preparedPreview;
    private ScriptVersion? InspectorVersion => KeepRunningVersion ? workingVersion : currentVersion;

    private static bool RequiresFirstFrame(ScriptVersion version, ProjectDocument document) =>
        version.Build.Components.Count > 0 ||
        ProjectReferences.Components(document.Sequence).Any(component => component.Enabled) ||
        document.Graphs.Any(graph => graph.Definition?.Components.Any(component => component.Enabled) == true ||
            graph.Graph.Nodes.Any(node => node.Kind is "Code" or "Draw")) ||
        document.Graph?.Nodes.Any(node => node.Kind is "Code" or "Draw") == true;

    private void RememberVersion(ProjectFile project, ScriptVersion version)
    {
        workingVersion = version;
        LastScriptBuild.Save(host.DirectoryPath, project, version);
    }

    private bool RejectCandidate(ProjectFile project, ScriptVersion version, Exception failure)
    {
        if (!trust.IsTrusted || !ReferenceEquals(currentVersion, version) ||
            project.Document.TimelineId != Document.TimelineId || project.Path != File?.Path)
        {
            return false;
        }
        // When reopening a failed draft, consider only entries from this project that passed first-frame validation.
        var previous = workingVersion ?? LastScriptBuild.Load(host.DirectoryPath, project);
        if (previous?.Matches(version.Scripts, project.Document.Resources, project.Document.Graphs) == true)
        {
            previous = null;
        }
        workingVersion = previous;
        previewFailure = (version, Document.TimelineId, failure.Message);
        ReleaseInspectorWorker();
        InspectSelection();
        RefreshPinnedInspectors();
        if (previous is null)
        {
            return false;
        }
        LogEditorMessage("Error", "Preview", CompilationStatus ?? failure.Message,
            timelineId: Document.TimelineId, stack: failure.StackTrace);
        return true;
    }

    private void ClearPreparedPreview()
    {
        preparedPreview?.Picture.Dispose();
        preparedPreview = null;
    }

    private SKPicture? TakePreparedPreview(PreviewRequest request)
    {
        var ready = preparedPreview;
        preparedPreview = null;
        if (ready is { } first && first.Pipeline == request.Pipeline && first.Frame == request.Frame &&
            (request.Profile is null || request.Profile is { Exact: true, Simplified: false }))
        {
            // The candidate was already evaluated. Repeating it could duplicate logs, events or state changes on the first frame.
            request.Profile?.IncludeMaterial(first.Profile);
            if (request.Profile is { } profile)
            {
                profile.GpuVideoFrames += first.Profile.GpuVideoFrames;
                profile.CpuVideoFrames += first.Profile.CpuVideoFrames;
                profile.Decoder = first.Profile.Decoder;
                profile.VideoFallbackReason = first.Profile.VideoFallbackReason;
            }
            return first.Picture;
        }
        ready?.Picture.Dispose();
        return null;
    }
}
