using Avalonia.Controls;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.NodeEditor;

internal sealed class NodeNameEditor
{
    private readonly NodeLabelDraft draft;

    public NodeNameEditor(string name, string? labelId)
    {
        draft = new(name, labelId);
        Input = WorkbenchTemplates.NodeLabel(draft);
        if (labelId is not null)
        {
            Input.AttachedToVisualTree += (_, _) =>
            {
                UiLanguage.Changed += draft.Refresh;
                draft.Refresh();
            };
            Input.DetachedFromVisualTree += (_, _) => UiLanguage.Changed -= draft.Refresh;
        }
    }

    public TextBox Input { get; }
    public string Value => draft.Value;
}
