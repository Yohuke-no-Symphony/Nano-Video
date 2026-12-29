using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Pipeline;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private void RecordSavedEffects()
    {
        if (File is not { } file)
        {
            return;
        }
        // 工程撤销栈随打开工程重置。重做栈里的效果当前不存在，不能接管同路径的其他文件。
        foreach (var item in projectUndo)
        {
            item.RecordFirstSave(file);
        }
    }

    private Task CommitEffectStructureAsync(ProjectDocument before, ProjectDocument next, string action)
    {
        if (File is null || Document != before || pendingDocuments)
        {
            throw new InvalidOperationException(UiLanguage.Get("CompositionChanged"));
        }
        var checkedProject = ProjectEditPlan.Complete(before, next);
        if (checkedProject == before)
        {
            return Task.CompletedTask;
        }
        if (!model.Modified && !HasDraft)
        {
            return CommitStructureAsync(checkedProject, action);
        }

        // 已有草稿时让这次结构修改与编辑器一起留在内存，不能顺带发布未保存的其他文档。
        ApplyStructure(TimelineFiles.Capture(before), TimelineFiles.Capture(checkedProject), action);
        return Task.CompletedTask;
    }
}
