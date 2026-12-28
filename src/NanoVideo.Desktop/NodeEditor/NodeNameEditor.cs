using Avalonia.Controls;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.NodeEditor;

internal sealed class NodeNameEditor
{
    private readonly string original;
    private string displayed;

    public NodeNameEditor(string name, string? labelId)
    {
        original = name;
        displayed = labelId is null ? name : UiLanguage.Get(labelId);
        Input.Text = displayed;
        if (labelId is null)
        {
            return;
        }

        void Refresh()
        {
            if (Input.Text == displayed)
            {
                displayed = UiLanguage.Get(labelId);
                Input.Text = displayed;
            }
        }

        Input.AttachedToVisualTree += (_, _) =>
        {
            UiLanguage.Changed += Refresh;
            Refresh();
        };
        Input.DetachedFromVisualTree += (_, _) => UiLanguage.Changed -= Refresh;
    }

    public TextBox Input { get; } = new();

    // Applying an unrelated property must not save a translated default as a custom name.
    public string Value => Input.Text == displayed ? original : Input.Text ?? "";
}
