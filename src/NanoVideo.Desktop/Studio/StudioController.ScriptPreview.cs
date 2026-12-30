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
    private (FramePipeline Pipeline, FrameContext Frame, Action<SKCanvas> Render)? preparedPreview;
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
        // 再次打开失败草稿时，只考虑同工程中已经通过首帧检查的缓存。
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
        ReportFailure("Preview", failure, Document.TimelineId);
        return true;
    }

    private Task<Action<SKCanvas>> EvaluatePreviewAsync(PreviewRequest request, CancellationToken token)
    {
        var ready = preparedPreview;
        preparedPreview = null;
        if (ready is { } first && first.Pipeline == request.Pipeline && first.Frame == request.Frame &&
            (request.Profile is null || request.Profile is { Divisor: 1, Simplified: false }))
        {
            // 候选帧已求值。重复执行会让首帧产生两次日志、事件或脚本状态推进。
            token.ThrowIfCancellationRequested();
            return Task.FromResult(first.Render);
        }
        return request.Pipeline.EvaluatePreviewAsync(request.Frame, token, request.Profile);
    }
}
