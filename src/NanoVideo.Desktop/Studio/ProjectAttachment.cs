using NanoVideo.Application.Projects;
using NanoVideo.Application.Tasks;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.ScriptProjects;

namespace NanoVideo.Desktop.Studio;

internal sealed record ProjectAttachment(ProjectFile File, ScriptVersion? Build,
    Dictionary<string, (long Size, long Modified)> Observed, AssetTreeIndex? Index)
{
    internal static ProjectAttachment Create(ProjectFile file, ScriptVersion? build)
    {
        file = TimelineFiles.Prepare(file);
        file = file with { Document = ScriptAssets.Normalize(file.Document) };
        return new(file, build, StudioController.Observe(file), null);
    }

    internal static ProjectAttachment Prepare(ProjectOpenPlan plan, bool refresh, StudioTaskContext context)
    {
        var loaded = plan.Complete(refresh, (item, total, path) =>
            context.ReportProgress(new("Tasks.IndexAssets", item - 1, total, path)));
        // Keep the disk baseline from before compilation so edits during the build remain visible.
        var attachment = Create(loaded, null);
        var file = attachment.File;
        var document = file.Document;
        ScriptVersion? build = null;
        if (ScriptVersion.RequiresCompilation(document))
        {
            context.ReportProgress(new("Tasks.CompileScripts"));
            build = ScriptVersion.Compile(document.Scripts, context.CancellationToken, document.Resources,
                document.Graphs, file.DirectoryPath);
            // The tree must use the same port definitions and script table as the editor.
            document = build.ApplyDescriptors(document);
        }
        var index = AssetTreeIndex.Create(document, (completed, total, path) =>
            context.ReportProgress(new("Tasks.ResolveReferences", completed, total, path)), file.DirectoryPath);
        return attachment with { File = file with { Document = document }, Build = build, Index = index };
    }
}
