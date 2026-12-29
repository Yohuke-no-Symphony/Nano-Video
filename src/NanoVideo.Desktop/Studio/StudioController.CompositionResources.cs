using NanoVideo.Application.Projects;
using NanoVideo.Desktop.Compositions;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    internal Task ExtractCompositionAsync()
    {
        var clips = SequenceEditor.SelectedClips.ToArray();
        var selection = SequenceEditor.Selection;
        if (clips.Length == 0 && selection.ClipId is { } id)
        {
            clips = [id];
        }
        return EditCompositionResourceAsync(null, selection.TrackId, clips);
    }

    internal Task DetachCompositionAsync(Guid clipId) => EditCompositionResourceAsync(clipId, null, []);

    private async Task EditCompositionResourceAsync(Guid? detachId, Guid? trackId, Guid[] clips)
    {
        if (File is null)
        {
            return;
        }
        var expected = Document.TimelineId;
        await FlushScriptAsync();
        if (File is not { } file || Document.TimelineId != expected)
        {
            throw new InvalidOperationException(UiLanguage.Get("CompositionChanged"));
        }
        var before = Document;
        var folder = AssetFolders.RelativePath(before, assets.Model.CurrentFolder);
        var model = new CompositionResourceViewModel(before, clips, trackId, detachId, folder, file.Path);
        var dialog = new CompositionResourceWindow(model);
        var plan = await dialog.ShowDialog<CompositionResourcePlan?>(Window);
        if (plan is null)
        {
            return;
        }
        if (Document != before || File?.Path != file.Path)
        {
            throw new InvalidOperationException(UiLanguage.Get("CompositionChanged"));
        }
        plan.CheckNewFiles(file.Path);
        await CommitStructureAsync(plan.Document, detachId is null ? "CompositionExtract" : "CompositionDetach");
        SequenceEditor.Select(new(plan.TrackId, plan.ClipId));
    }
}
