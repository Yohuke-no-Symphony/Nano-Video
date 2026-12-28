using VisualMusic.Desktop.Library;
using VisualMusic.Desktop.Workbench;

namespace VisualMusic.Desktop.Studio;

internal sealed partial class StudioController
{
    private void InitializeLibrary()
    {
        var library = new LibraryView(host.DirectoryPath);
        Window.SetPanel(WorkbenchPanel.Library, library);
        library.AttachDropTarget(editor);
        library.GraphChanged += ChangeGraph;
        library.ConfirmCode = ConfirmExternalCodeAsync;
        library.ProjectChanged += result => Edit(CurrentDefinition is null ? result :
            WithGraph(result.Graph!, result with { Graph = Document.Graph }));
        library.CreateProject = entry => RunAsync(() => CreateAsync(false, entry));
        library.CreateTimeline = template => RunAsync(() => SaveAsync(template));
        void Refresh() => library.SetContext(File, GraphData, editor.SelectedIds, Document);
        Changed += Refresh;
        GraphNavigated += Refresh;
        editor.SelectionChanged += _ => Refresh();
        Refresh();
    }
}
