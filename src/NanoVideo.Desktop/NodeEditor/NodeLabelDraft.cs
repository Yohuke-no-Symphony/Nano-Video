using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.NodeEditor;

internal sealed class NodeLabelDraft : ObservableObject
{
    private readonly string original;
    private readonly string? labelId;
    private string displayed;

    public NodeLabelDraft(string name, string? labelId)
    {
        original = name;
        this.labelId = labelId;
        displayed = labelId is null ? name : UiLanguage.Get(labelId);
        Text = displayed;
    }

    public string Text
    {
        get;
        set => SetProperty(ref field, value ?? "");
    }

    // Applying a different property must not save a translated default as a custom name.
    public string Value => Text == displayed ? original : Text;

    internal void Refresh()
    {
        if (labelId is not null && Text == displayed)
        {
            Text = displayed = UiLanguage.Get(labelId);
        }
    }
}
