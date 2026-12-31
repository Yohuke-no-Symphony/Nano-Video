using Avalonia.Controls;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed class PinnedInspector(TimelineEditorViewModel editor, TimelineSelection selection, Guid? resourceId,
    string title)
{
    public Guid TimelineId { get; } = editor.Document.TimelineId;
    public TimelineSelection Selection { get; set; } = selection;
    public Guid? ResourceId { get; } = resourceId;
    public string Title { get; set; } = title;
    public TextSelectionModel Text { get; } = new(editor, selection.ClipId ?? Guid.Empty);
    internal HashSet<(Guid Id, string Slot)> Collapsed { get; } = [];
    public ScrollViewer Page { get; } = WorkbenchTemplates.InspectorPage();
    public StackPanel Fields => (StackPanel)Page.Content!;
    public WorkbenchTool Tool { get; set; } = null!;
}
