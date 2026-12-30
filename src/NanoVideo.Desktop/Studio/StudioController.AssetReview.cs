using Avalonia.Controls;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Workbench;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private async Task<bool> ReviewAssetChangesAsync(ProjectFile file, EditorChangeSet changes, string title, Action checkCurrent)
    {
        var plan = await Task.Run(() => new EditorAssetPlan(file, changes.AssetEdits));
        checkCurrent();
        var actions = Row();
        var summary = new ScrollViewer { Content = Label(plan.Summary), MaxHeight = 440 };
        var dialog = Dialog(title, Column(summary, actions), 620);
        actions.Children.Add(Button(UiLanguage.Resource("Cancel"), dialog.Close));
        actions.Children.Add(Button(UiLanguage.Resource("EditorToolApply"), () => dialog.Close(true), true));
        if (!await dialog.ShowDialog<bool>(Window))
        {
            return false;
        }
        checkCurrent();
        var (document, historyFiles) = plan.Apply();
        RecordProject(file.Document, document, "HistoryBatch", historyFiles);
        Apply(document);
        RememberAssetState();
        return true;
    }
}
