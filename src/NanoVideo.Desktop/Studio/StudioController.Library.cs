using NanoVideo.Desktop.Library;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private void InitializeLibrary()
    {
        var library = new LibraryView(host.DirectoryPath, Operations);
        Opened += () => library.ProjectId = ProjectId;
        library.Failed += (error, path) =>
        {
            if (!closing)
            {
                LogEditorMessage("Error", "Asset", error.Message, path: path, stack: error.StackTrace);
            }
        };
        Window.SetPanel(WorkbenchPanel.Library, library);
        library.AttachDropTarget(editor);
        InitializeAssetDrops();
        library.GraphChanged += ChangeGraph;
        library.ConfirmCode = ConfirmExternalCodeAsync;
        library.ProjectChanged += result => Edit(
            WithGraph(result.Graph!, result with { Graph = Document.Graph }));
        library.CreateProject = entry => RunAsync(() => CreateAsync(false, entry));
        library.CreateTimeline = template => RunAsync(() => SaveAsync(template));
        void Refresh()
        {
            var editable = CurrentDefinition is not null && !IsPreset;
            assets.Model.HasEditableGraph = editable;
            library.SetContext(File, GraphData, editor.SelectedIds, Document, editable);
        }
        Changed += Refresh;
        Persisted += Refresh;
        GraphNavigated += Refresh;
        editor.SelectionChanged += _ => Refresh();
        Refresh();
    }
}
