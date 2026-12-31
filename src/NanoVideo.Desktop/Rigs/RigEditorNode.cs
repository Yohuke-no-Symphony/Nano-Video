using Avalonia;

namespace NanoVideo.Desktop.Rigs;

internal sealed record RigEditorNode(Guid Id, string Name, bool Layer, int Depth, bool Expandable, bool Expanded,
    bool Visible, bool Locked)
{
    public Thickness Indent => new(Math.Min(Depth, 5) * 10, 0, 0, 0);
    public string Arrow => Expanded ? "ChevronDown" : "ChevronRight";
    public string Eye => Visible ? "Eye" : "EyeOff";
    public string Lock => Locked ? "Lock" : "Unlock";
}
